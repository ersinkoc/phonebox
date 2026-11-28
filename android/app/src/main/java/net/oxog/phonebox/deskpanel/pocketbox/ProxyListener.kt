package net.oxog.phonebox.deskpanel.pocketbox

import android.util.Base64
import io.netty.bootstrap.Bootstrap
import io.netty.bootstrap.ServerBootstrap
import io.netty.buffer.ByteBuf
import io.netty.buffer.UnpooledByteBufAllocator
import io.netty.channel.Channel
import io.netty.channel.ChannelHandlerContext
import io.netty.channel.ChannelInboundHandlerAdapter
import io.netty.channel.ChannelInitializer
import io.netty.channel.ChannelOption
import io.netty.channel.FixedRecvByteBufAllocator
import io.netty.channel.nio.NioEventLoopGroup
import io.netty.channel.socket.ChannelInputShutdownEvent
import io.netty.channel.socket.DuplexChannel
import io.netty.channel.socket.SocketChannel
import io.netty.channel.socket.nio.NioServerSocketChannel
import io.netty.channel.socket.nio.NioSocketChannel
import io.netty.handler.codec.ByteToMessageDecoder
import io.netty.handler.codec.http.DefaultFullHttpResponse
import io.netty.handler.codec.http.FullHttpRequest
import io.netty.handler.codec.http.HttpHeaderNames
import io.netty.handler.codec.http.HttpMethod
import io.netty.handler.codec.http.HttpObjectAggregator
import io.netty.handler.codec.http.HttpResponseStatus
import io.netty.handler.codec.http.HttpServerCodec
import io.netty.handler.codec.http.HttpUtil
import io.netty.handler.codec.http.HttpVersion
import io.netty.handler.codec.socksx.v5.*
import io.netty.handler.proxy.Socks5ProxyHandler
import io.netty.handler.proxy.HttpProxyHandler
import io.netty.handler.timeout.IdleStateEvent
import io.netty.handler.timeout.IdleStateHandler
import io.netty.resolver.NoopAddressResolverGroup
import io.netty.util.NetUtil
import io.netty.util.ReferenceCountUtil
import java.io.Closeable
import java.io.IOException
import java.net.InetAddress
import java.net.Inet4Address
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.util.Collections
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Semaphore
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicLong

/** Authenticates local clients and forwards TCP streams directly or through a configured proxy. */
internal class ProxyListener(
    private val accounts: ProxyProfiles, private val source: Upstream?, private val accepts: (InetAddress) -> Boolean = { true },
) : Closeable {
    data class Upstream(val address: InetSocketAddress, val http: Boolean) {
        fun handler() = if (http) HttpProxyHandler(address) else Socks5ProxyHandler(address)
    }

    private val io = NioEventLoopGroup(1)
    private val dns = ThreadPoolExecutor(2, 2, 30, TimeUnit.SECONDS, ArrayBlockingQueue(32),
        { task -> Thread(task, "pocketbox-proxy-dns").apply { isDaemon = true } }).apply { allowCoreThreadTimeOut(true) }
    private val slots = Semaphore(32)
    private val clients = Collections.newSetFromMap(ConcurrentHashMap<Channel, Boolean>())
    private val authorized = ConcurrentHashMap<Channel, String>()
    private var server: Channel? = null

    val running: Boolean get() = server?.isActive == true
    val port: Int get() = (server?.localAddress() as? InetSocketAddress)?.port ?: 0

    fun start(address: InetSocketAddress) {
        val bind = ServerBootstrap().group(io).channel(NioServerSocketChannel::class.java)
            .option(ChannelOption.SO_BACKLOG, 16)
            .childOption(ChannelOption.ALLOCATOR, UnpooledByteBufAllocator.DEFAULT)
            .childOption(ChannelOption.RCVBUF_ALLOCATOR, receiveBuffer())
            .childOption(ChannelOption.ALLOW_HALF_CLOSURE, true)
            .childHandler(object : ChannelInitializer<SocketChannel>() {
                override fun initChannel(channel: SocketChannel) {
                    if (!accepts(channel.remoteAddress().address) || !slots.tryAcquire()) {
                        channel.close()
                        return
                    }
                    clients.add(channel)
                    val deadline = channel.eventLoop().schedule({ channel.close() }, 10, TimeUnit.SECONDS)
                    channel.closeFuture().addListener {
                        deadline.cancel(false)
                        clients.remove(channel)
                        slots.release()
                    }
                    channel.pipeline().addLast(object : ByteToMessageDecoder() {
                        override fun decode(ctx: ChannelHandlerContext, data: ByteBuf, out: MutableList<Any>) {
                            if (!data.isReadable) return
                            val socks = data.getUnsignedByte(data.readerIndex()).toInt() == 5
                            val pipeline = ctx.pipeline()
                            if (socks) {
                                pipeline.addLast("encoder", Socks5ServerEncoder.DEFAULT)
                                pipeline.addLast("decoder", Socks5InitialRequestDecoder())
                            } else {
                                pipeline.addLast("http", HttpServerCodec(4096, 8192, 8192))
                                pipeline.addLast("aggregate", HttpObjectAggregator(0))
                            }
                            pipeline.addLast(Handshake(socks) { deadline.cancel(false) })
                            pipeline.remove(this)
                        }
                    })
                }
            }).bind(address)
        server = bind.channel()
        if (!bind.await(4000) || !bind.isSuccess) throw IOException("Could not bind the proxy port.")
    }

    fun revoke(username: String) {
        authorized.forEach { (client, profile) -> if (profile == username) client.close() }
    }

    override fun close() {
        server?.close()
        clients.forEach { it.close() }
        dns.shutdownNow()
        io.shutdownGracefully(0, 2, TimeUnit.SECONDS)
    }

    private inner class Handshake(private val socks: Boolean, private val ready: () -> Unit) : ChannelInboundHandlerAdapter() {
        private var account: ProxyProfiles.Profile? = null
        private var connecting = false
        private var backend: Channel? = null

        override fun channelRead(ctx: ChannelHandlerContext, message: Any) {
            try {
                if (connecting) { ctx.close(); return }
                when (message) {
                    is Socks5InitialRequest -> {
                        if (!message.decoderResult().isSuccess || Socks5AuthMethod.PASSWORD !in message.authMethods()) {
                            replyAndClose(ctx, DefaultSocks5InitialResponse(Socks5AuthMethod.UNACCEPTED))
                        } else {
                            ctx.writeAndFlush(DefaultSocks5InitialResponse(Socks5AuthMethod.PASSWORD))
                            ctx.pipeline().replace("decoder", "decoder", Socks5PasswordAuthRequestDecoder())
                        }
                    }
                    is Socks5PasswordAuthRequest -> {
                        account = if (message.decoderResult().isSuccess) accounts.authenticate(message.username(), message.password()) else null
                        if (account == null) replyAndClose(ctx, DefaultSocks5PasswordAuthResponse(Socks5PasswordAuthStatus.FAILURE))
                        else {
                            ctx.writeAndFlush(DefaultSocks5PasswordAuthResponse(Socks5PasswordAuthStatus.SUCCESS))
                            ctx.pipeline().replace("decoder", "decoder", Socks5CommandRequestDecoder())
                        }
                    }
                    is Socks5CommandRequest -> {
                        val profile = account
                        val target = target(message.dstAddr(), message.dstPort())
                        val failure = when {
                            profile == null || !message.decoderResult().isSuccess -> Socks5CommandStatus.FAILURE
                            message.type() != Socks5CommandType.CONNECT -> Socks5CommandStatus.COMMAND_UNSUPPORTED
                            target == null -> Socks5CommandStatus.FORBIDDEN
                            else -> null
                        }
                        if (failure == null && profile != null && target != null) {
                            connect(ctx, profile, target, message.dstAddrType())
                        } else replyAndClose(ctx, DefaultSocks5CommandResponse(failure ?: Socks5CommandStatus.FAILURE, message.dstAddrType()))
                    }
                    is FullHttpRequest -> httpConnect(ctx, message)
                    else -> ctx.close()
                }
            } finally {
                ReferenceCountUtil.release(message)
            }
        }

        private fun httpConnect(ctx: ChannelHandlerContext, request: FullHttpRequest) {
            if (!request.decoderResult().isSuccess || request.content().isReadable ||
                HttpUtil.getContentLength(request, 0L) != 0L || request.headers().contains(HttpHeaderNames.TRANSFER_ENCODING)) {
                replyAndClose(ctx, http(HttpResponseStatus.BAD_REQUEST))
                return
            }
            if (request.method() != HttpMethod.CONNECT) {
                replyAndClose(ctx, http(HttpResponseStatus.METHOD_NOT_ALLOWED))
                return
            }
            val basic = request.headers().getAll(HttpHeaderNames.PROXY_AUTHORIZATION).singleOrNull()
            val profile = basic?.takeIf { it.startsWith("Basic ", ignoreCase = true) && it.length <= 180 }?.let {
                val pair = runCatching { String(Base64.decode(it.substring(6), Base64.NO_WRAP), Charsets.US_ASCII) }.getOrNull()
                val split = pair?.indexOf(':') ?: -1
                if (pair == null || split < 1) null else accounts.authenticate(pair.substring(0, split), pair.substring(split + 1))
            }
            if (profile == null) {
                val response = http(HttpResponseStatus.PROXY_AUTHENTICATION_REQUIRED)
                response.headers().set(HttpHeaderNames.PROXY_AUTHENTICATE, "Basic realm=\"PocketBox\"")
                replyAndClose(ctx, response)
                return
            }
            val colon = request.uri().lastIndexOf(':')
            val address = if (colon > 0) target(request.uri().substring(0, colon).removeSurrounding("[", "]"),
                request.uri().substring(colon + 1).toIntOrNull() ?: 0) else null
            if (address == null) replyAndClose(ctx, http(HttpResponseStatus.BAD_REQUEST))
            else connect(ctx, profile, address, null)
        }

        private fun connect(ctx: ChannelHandlerContext, profile: ProxyProfiles.Profile, target: InetSocketAddress,
                            type: Socks5AddressType?) {
            connecting = true
            ctx.channel().config().isAutoRead = false
            if (source != null) {
                openTarget(ctx, profile, listOf(target), type)
                return
            }
            try {
                dns.execute {
                    val resolved = runCatching { InetAddress.getAllByName(target.hostString).asSequence()
                        .filter { internetAddress(it) && NetworkInterface.getByInetAddress(it) == null }
                        .sortedBy { it !is Inet4Address }.take(3).map { InetSocketAddress(it, target.port) }.toList()
                    }.getOrDefault(emptyList())
                    runCatching {
                        ctx.executor().execute {
                            if (!ctx.channel().isActive) return@execute
                            if (resolved.isEmpty()) unavailable(ctx, type) else openTarget(ctx, profile, resolved, type)
                        }
                    }
                }
            } catch (_: java.util.concurrent.RejectedExecutionException) { unavailable(ctx, type) }
        }

        private fun unavailable(ctx: ChannelHandlerContext, type: Socks5AddressType?) {
            if (type == null) replyAndClose(ctx, http(HttpResponseStatus.BAD_GATEWAY))
            else replyAndClose(ctx, DefaultSocks5CommandResponse(Socks5CommandStatus.HOST_UNREACHABLE, type))
        }

        private fun openTarget(ctx: ChannelHandlerContext, profile: ProxyProfiles.Profile, addresses: List<InetSocketAddress>,
                               type: Socks5AddressType?) {
            val client = ctx.channel()
            if (!accounts.current(profile)) { client.close(); return }
            val proxy = source?.handler()
            proxy?.setConnectTimeoutMillis(5000)
            val connection = Bootstrap().group(client.eventLoop()).channel(NioSocketChannel::class.java)
                .resolver(NoopAddressResolverGroup.INSTANCE)
                .option(ChannelOption.CONNECT_TIMEOUT_MILLIS, 3000)
                .option(ChannelOption.ALLOCATOR, UnpooledByteBufAllocator.DEFAULT)
                .option(ChannelOption.RCVBUF_ALLOCATOR, receiveBuffer())
                .option(ChannelOption.ALLOW_HALF_CLOSURE, true)
                .handler(object : ChannelInitializer<SocketChannel>() {
                    override fun initChannel(channel: SocketChannel) {
                        if (proxy != null) channel.pipeline().addLast(proxy)
                        channel.pipeline().addLast(object : ChannelInboundHandlerAdapter() {
                            override fun exceptionCaught(ctx: ChannelHandlerContext, cause: Throwable) { ctx.close() }
                        })
                    }
                }).connect(addresses.first())
            val remote = connection.channel()
            backend = remote
            client.closeFuture().addListener { remote.close() }
            val established: io.netty.util.concurrent.Future<*> = proxy?.connectFuture() ?: connection
            established.addListener { finished ->
                if (!client.isActive) { remote.close(); return@addListener }
                if (!finished.isSuccess || !accounts.current(profile)) {
                    remote.close()
                    if (addresses.size > 1 && accounts.current(profile)) openTarget(ctx, profile, addresses.drop(1), type)
                    else unavailable(ctx, type)
                    return@addListener
                }
                ready()
                authorized[client] = profile.username
                profile.sessions.incrementAndGet()
                profile.lastSeen.set(System.currentTimeMillis())
                client.closeFuture().addListener {
                    authorized.remove(client)
                    profile.sessions.decrementAndGet()
                }
                if (!accounts.current(profile)) { client.close(); return@addListener }
                remote.config().isAutoRead = false
                attachRelay(remote, client, profile.download)
                // Queue the success reply before forwarding any bytes received with the upstream handshake.
                val reply = if (type == null) http(HttpResponseStatus.OK) else DefaultSocks5CommandResponse(Socks5CommandStatus.SUCCESS, type)
                ctx.writeAndFlush(reply).addListener { if (!it.isSuccess) client.close() }
                val pipeline = ctx.pipeline()
                if (socks) { pipeline.remove("decoder"); pipeline.remove("encoder") }
                else { pipeline.remove("aggregate"); pipeline.remove("http") }
                pipeline.remove(this)
                attachRelay(client, remote, profile.upload)
                client.read()
                remote.read()
            }
            connection.addListener { if (!it.isSuccess) remote.close() }
        }

        override fun channelInactive(ctx: ChannelHandlerContext) { backend?.close(); ctx.fireChannelInactive() }
        override fun exceptionCaught(ctx: ChannelHandlerContext, cause: Throwable) { ctx.close() }
    }

    private fun attachRelay(channel: Channel, peer: Channel, meter: AtomicLong) {
        channel.pipeline().addLast(IdleStateHandler(0, 0, 300), object : ChannelInboundHandlerAdapter() {
            override fun channelRead(ctx: ChannelHandlerContext, message: Any) {
                if (message !is ByteBuf || !peer.isActive) {
                    ReferenceCountUtil.release(message)
                    ctx.close()
                    return
                }
                val size = message.readableBytes().toLong()
                peer.writeAndFlush(message).addListener {
                    if (it.isSuccess) {
                        meter.addAndGet(size)
                        ctx.read()
                    } else ctx.close()
                }
            }

            override fun userEventTriggered(ctx: ChannelHandlerContext, event: Any) {
                when (event) {
                    is ChannelInputShutdownEvent -> {
                        val sender = ctx.channel() as DuplexChannel
                        val receiver = peer as DuplexChannel
                        receiver.shutdownOutput().addListener { if (!it.isSuccess || sender.isOutputShutdown) ctx.close() }
                    }
                    is IdleStateEvent -> ctx.close()
                    else -> ctx.fireUserEventTriggered(event)
                }
            }

            override fun channelInactive(ctx: ChannelHandlerContext) { peer.close(); ctx.fireChannelInactive() }
            override fun exceptionCaught(ctx: ChannelHandlerContext, cause: Throwable) { ctx.close() }
        })
    }

    companion object {
        init { System.setProperty("io.netty.noUnsafe", "true") }

        private fun receiveBuffer() = FixedRecvByteBufAllocator(16384).maxMessagesPerRead(1)
        private fun http(status: HttpResponseStatus) = DefaultFullHttpResponse(HttpVersion.HTTP_1_1, status).apply {
            headers().setInt(HttpHeaderNames.CONTENT_LENGTH, 0)
        }
        private fun replyAndClose(ctx: ChannelHandlerContext, response: Any) {
            ctx.writeAndFlush(response).addListener { ctx.close() }
        }

        private fun target(host: String?, port: Int): InetSocketAddress? {
            if (port !in 1..65535 || host.isNullOrBlank() || host.length > 253) return null
            val bytes = NetUtil.createByteArrayFromIpAddressString(host)
            if (bytes != null) {
                val addr = InetAddress.getByAddress(bytes)
                if (!internetAddress(addr)) return null
            } else {
                val name = host.trimEnd('.')
                if (name.endsWith(".localhost", true) || name.endsWith(".local", true) ||
                    '.' !in name || name.none(Char::isLetter) ||
                    name.split('.').any { !it.matches(Regex("[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?")) }) return null
            }
            return InetSocketAddress.createUnresolved(host, port)
        }

        private fun internetAddress(address: InetAddress): Boolean {
            if (address.isAnyLocalAddress || address.isLoopbackAddress || address.isLinkLocalAddress ||
                address.isSiteLocalAddress || address.isMulticastAddress) return false
            val bytes = address.address
            val first = bytes[0].toInt() and 0xff
            return if (address is Inet4Address) first in 1..223 && !(first == 100 && (bytes[1].toInt() and 0xc0) == 0x40)
                else first and 0xfe != 0xfc
        }
    }
}
