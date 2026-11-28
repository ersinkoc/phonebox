package net.oxog.phonebox.deskpanel.pocketbox

import io.netty.buffer.ByteBuf
import io.netty.channel.Channel
import io.netty.channel.ChannelHandlerContext
import io.netty.channel.ChannelInboundHandlerAdapter
import io.netty.channel.ChannelOutboundHandlerAdapter
import io.netty.channel.ChannelPromise
import io.netty.channel.socket.ChannelInputShutdownEvent
import io.netty.handler.codec.http.DefaultFullHttpResponse
import io.netty.handler.codec.http.HttpClientCodec
import io.netty.handler.codec.http.HttpContent
import io.netty.handler.codec.http.HttpHeaderNames
import io.netty.handler.codec.http.HttpHeaderValues
import io.netty.handler.codec.http.HttpMessage
import io.netty.handler.codec.http.HttpObject
import io.netty.handler.codec.http.HttpRequest
import io.netty.handler.codec.http.HttpResponse
import io.netty.handler.codec.http.HttpResponseStatus
import io.netty.handler.codec.http.HttpUtil
import io.netty.handler.codec.http.HttpVersion
import io.netty.handler.codec.http.LastHttpContent
import io.netty.handler.flow.FlowControlHandler
import io.netty.handler.timeout.IdleStateEvent
import io.netty.handler.timeout.IdleStateHandler
import io.netty.util.ReferenceCountUtil
import java.util.concurrent.atomic.AtomicLong

internal fun proxyHttpError(status: HttpResponseStatus) =
    DefaultFullHttpResponse(HttpVersion.HTTP_1_1, status).apply {
        headers().setInt(HttpHeaderNames.CONTENT_LENGTH, 0)
        headers().set(HttpHeaderNames.CONNECTION, HttpHeaderValues.CLOSE)
    }

internal fun supportedHttpFraming(message: HttpMessage): Boolean {
    val encodings = message.headers().getAll(HttpHeaderNames.TRANSFER_ENCODING)
    return encodings.isEmpty() || message.protocolVersion() == HttpVersion.HTTP_1_1 &&
        encodings.singleOrNull().equals("chunked", true) && !HttpUtil.isContentLengthSet(message)
}

internal fun cleanProxyHeaders(message: HttpMessage, close: Boolean = true) {
    val headers = message.headers()
    val length = headers.get(HttpHeaderNames.CONTENT_LENGTH)
    val chunked = HttpUtil.isTransferEncodingChunked(message)
    for (value in headers.getAll(HttpHeaderNames.CONNECTION)) {
        for (name in value.split(',')) headers.remove(name.trim())
    }
    headers.remove(HttpHeaderNames.CONNECTION)
    headers.remove(HttpHeaderNames.PROXY_AUTHORIZATION)
    headers.remove(HttpHeaderNames.PROXY_AUTHENTICATE)
    headers.remove("Proxy-Authentication-Info")
    headers.remove("Proxy-Connection")
    headers.remove("Keep-Alive")
    headers.remove(HttpHeaderNames.TE)
    headers.remove(HttpHeaderNames.TRAILER)
    headers.remove(HttpHeaderNames.UPGRADE)
    headers.remove(HttpHeaderNames.TRANSFER_ENCODING)
    if (chunked && message.protocolVersion() == HttpVersion.HTTP_1_1) HttpUtil.setTransferEncodingChunked(message, true)
    else if (!chunked && length != null) headers.set(HttpHeaderNames.CONTENT_LENGTH, length)
    if (close) headers.set(HttpHeaderNames.CONNECTION, HttpHeaderValues.CLOSE)
}

/**
 * One authenticated HTTP exchange. Each read resumes after its peer has written the previous
 * chunk and the current decoder call has finished dispatching its messages.
 */
internal fun forwardHttp(client: Channel, remote: Channel, request: HttpRequest, profile: ProxyProfiles.Profile) {
    client.pipeline().addBefore("http", "downloadMeter", WireMeter(profile.download))
    client.pipeline().addLast(RequestBody(remote))
    remote.pipeline().addLast(WireMeter(profile.upload), HttpClientCodec(4096, 8192, 8192),
        FlowControlHandler(), IdleStateHandler(0, 0, 300), Response(client, request.protocolVersion()))
    remote.writeAndFlush(request).addListener {
        if (it.isSuccess) {
            client.read()
            remote.read()
        } else client.close()
    }
}

private class WireMeter(private val bytes: AtomicLong) : ChannelOutboundHandlerAdapter() {
    override fun write(ctx: ChannelHandlerContext, message: Any, promise: ChannelPromise) {
        val size = (message as? ByteBuf)?.readableBytes()?.toLong() ?: 0
        val written = promise.unvoid()
        if (size > 0) written.addListener { if (it.isSuccess) bytes.addAndGet(size) }
        ctx.write(message, written)
    }
}

private class RequestBody(private val remote: Channel) : ChannelInboundHandlerAdapter() {
    private var finished = false

    override fun channelRead(ctx: ChannelHandlerContext, message: Any) {
        if (finished || message !is HttpContent || !message.decoderResult().isSuccess || !remote.isActive) {
            ReferenceCountUtil.release(message)
            ctx.close()
            return
        }
        if (message is LastHttpContent) {
            finished = true
            if (!message.trailingHeaders().isEmpty) message.trailingHeaders().clear()
        }
        remote.writeAndFlush(message).addListener {
            if (!it.isSuccess) ctx.close()
            else if (!finished) ctx.executor().execute { ctx.read() }
        }
    }

    override fun userEventTriggered(ctx: ChannelHandlerContext, event: Any) {
        if (event is ChannelInputShutdownEvent && !finished) ctx.close()
        else ctx.fireUserEventTriggered(event)
    }

    override fun exceptionCaught(ctx: ChannelHandlerContext, cause: Throwable) { ctx.close() }
}

private class Response(private val client: Channel, private val version: HttpVersion) : ChannelInboundHandlerAdapter() {
    private var finalResponse = false
    private var finished = false

    override fun channelRead(ctx: ChannelHandlerContext, message: Any) {
        if (!client.isActive || finished || message !is HttpObject || !message.decoderResult().isSuccess ||
            message is HttpResponse && (!supportedHttpFraming(message) || message.status().code() == 101)) {
            ReferenceCountUtil.release(message)
            fail()
            ctx.close()
            return
        }
        if (message is HttpResponse) {
            finalResponse = message.status().code() >= 200
            message.setProtocolVersion(version)
            cleanProxyHeaders(message, close = finalResponse)
        }
        if (message is LastHttpContent) {
            finished = finalResponse
            if (!message.trailingHeaders().isEmpty) message.trailingHeaders().clear()
        }
        client.writeAndFlush(message).addListener {
            if (finished || !it.isSuccess) client.close()
            else ctx.executor().execute { ctx.read() }
        }
    }

    private fun fail() {
        if (finished || !client.isActive) return
        finished = true
        if (finalResponse) client.close()
        else client.writeAndFlush(proxyHttpError(HttpResponseStatus.BAD_GATEWAY)).addListener { client.close() }
    }

    override fun userEventTriggered(ctx: ChannelHandlerContext, event: Any) {
        if (event is IdleStateEvent || event is ChannelInputShutdownEvent) { fail(); ctx.close() }
        else ctx.fireUserEventTriggered(event)
    }

    override fun channelInactive(ctx: ChannelHandlerContext) { fail(); ctx.fireChannelInactive() }
    override fun exceptionCaught(ctx: ChannelHandlerContext, cause: Throwable) { fail(); ctx.close() }
}
