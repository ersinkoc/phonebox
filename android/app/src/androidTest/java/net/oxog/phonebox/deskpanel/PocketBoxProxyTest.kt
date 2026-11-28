package net.oxog.phonebox.deskpanel

import android.content.Context
import android.content.ContextWrapper
import android.util.Base64
import android.os.SystemClock
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import net.oxog.phonebox.deskpanel.pocketbox.DeviceStatus
import net.oxog.phonebox.deskpanel.pocketbox.ProxyListener
import net.oxog.phonebox.deskpanel.pocketbox.ProxyProfiles
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import java.io.ByteArrayOutputStream
import java.io.Closeable
import java.io.DataInputStream
import java.io.EOFException
import java.net.InetAddress
import java.net.Inet4Address
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketException
import java.util.UUID
import java.util.concurrent.Executors

@RunWith(AndroidJUnit4::class)
class PocketBoxProxyTest {
    @Test fun authenticatedClientsShareSocksUpstreamAndKeepSeparateTotals() = exercise(http = false)

    @Test fun authenticatedClientsShareHttpUpstreamAndKeepSeparateTotals() = exercise(http = true)

    @Test fun aPublicNumberedLanAcceptsOnlyPeersInItsPrefix() {
        val lan = DeviceStatus.LanAddress("wlan0", InetAddress.getByName("172.144.16.1") as Inet4Address, 24)
        assertTrue(lan.contains(InetAddress.getByName("172.144.16.90")))
        assertFalse(lan.contains(InetAddress.getByName("172.144.17.90")))
        assertFalse(lan.contains(InetAddress.getByName("127.0.0.1")))
    }

    private fun exercise(http: Boolean) {
        val targetContext = InstrumentationRegistry.getInstrumentation().targetContext
        val pref = "proxy-test-" + UUID.randomUUID()
        val context = object : ContextWrapper(targetContext) {
            override fun getSharedPreferences(name: String?, mode: Int) = super.getSharedPreferences(pref, mode)
        }
        try {
            val accounts = ProxyProfiles(context)
            val laptop = accounts.add("Laptop")
            val tablet = accounts.add("Tablet")
            assertNotEquals(laptop.username, tablet.username)
            assertNotEquals(laptop.password, tablet.password)
            EchoProxy(http).use { upstream ->
                ProxyListener(accounts, ProxyListener.Upstream(address(upstream.port), http)).use { listener ->
                    listener.start(address(0))
                    assertTrue(listener.running)
                    connect(listener.port).use { guest ->
                        guest.getOutputStream().write(byteArrayOf(5, 1, 0))
                        assertArrayEquals(byteArrayOf(5, -1), read(guest, 2))
                    }
                    connect(listener.port).use { incorrect ->
                        assertFalse(socksAuth(incorrect, laptop.username, tablet.password))
                    }
                    connect(listener.port).use { guest ->
                        sendConnect(guest)
                        assertTrue(header(guest).startsWith("HTTP/1.1 407 "))
                    }
                    connect(listener.port).use { first ->
                        assertTrue(socksAuth(first, laptop.username, laptop.password))
                        val domain = "example.com".toByteArray()
                        first.getOutputStream().write(byteArrayOf(5, 1, 0, 3, domain.size.toByte()) + domain + byteArrayOf(1, -69))
                        val response = DataInputStream(first.getInputStream())
                        assertEquals(5, response.readUnsignedByte())
                        assertEquals(0, response.readUnsignedByte())
                        response.readUnsignedByte()
                        when (response.readUnsignedByte()) {
                            1 -> response.readFully(ByteArray(4))
                            3 -> response.readFully(ByteArray(response.readUnsignedByte()))
                            4 -> response.readFully(ByteArray(16))
                            else -> fail("Unexpected bound address type")
                        }
                        response.readUnsignedShort()
                        connect(listener.port).use { second ->
                            sendConnect(second, tablet)
                            assertTrue(header(second).startsWith("HTTP/1.1 200 "))
                            exchange(first, "one")
                            exchange(second, "second")
                            // A receiver can read from the kernel before Netty's write-completion listener runs.
                            val deadline = SystemClock.elapsedRealtime() + 2000
                            var samples = accounts.snapshot()
                            while (samples.getJSONObject(1).getLong("downloadBytes") < 6 && SystemClock.elapsedRealtime() < deadline) {
                                SystemClock.sleep(10)
                                samples = accounts.snapshot()
                            }
                            val a = samples.getJSONObject(0)
                            val b = samples.getJSONObject(1)
                            assertEquals("3", a.getString("uploadBytes"))
                            assertEquals("3", a.getString("downloadBytes"))
                            assertEquals("6", b.getString("uploadBytes"))
                            assertEquals("6", b.getString("downloadBytes"))
                            assertEquals(1, a.getInt("sessions"))
                            assertEquals(1, b.getInt("sessions"))
                            accounts.checkpoint()
                            assertEquals("6", ProxyProfiles(context).snapshot().getJSONObject(1).getString("downloadBytes"))
                            assertTrue(accounts.remove(laptop.username))
                            listener.revoke(laptop.username)
                            assertEquals(-1, first.getInputStream().read())
                            connect(listener.port).use { revoked ->
                                assertFalse(socksAuth(revoked, laptop.username, laptop.password))
                            }
                        }
                    }
                }
            }
        } finally {
            targetContext.getSharedPreferences(pref, Context.MODE_PRIVATE).edit().clear().commit()
        }
    }

    private fun address(port: Int) = InetSocketAddress("127.0.0.1", port)

    private fun connect(port: Int) = Socket().apply { soTimeout = 4000; connect(address(port), 2000) }

    private fun read(socket: Socket, size: Int): ByteArray =
        ByteArray(size).also { DataInputStream(socket.getInputStream()).readFully(it) }

    private fun socksAuth(socket: Socket, user: String, password: String): Boolean {
        socket.getOutputStream().write(byteArrayOf(5, 1, 2))
        assertArrayEquals(byteArrayOf(5, 2), read(socket, 2))
        val u = user.toByteArray()
        val p = password.toByteArray()
        socket.getOutputStream().write(byteArrayOf(1, u.size.toByte()) + u + byteArrayOf(p.size.toByte()) + p)
        return read(socket, 2).contentEquals(byteArrayOf(1, 0))
    }

    private fun sendConnect(socket: Socket, credential: ProxyProfiles.NewCredentials? = null) {
        val auth = credential?.let {
            val raw = (it.username + ":" + it.password).toByteArray()
            "Proxy-Authorization: Basic " + Base64.encodeToString(raw, Base64.NO_WRAP) + "\r\n"
        } ?: ""
        socket.getOutputStream().write(("CONNECT example.com:443 HTTP/1.1\r\nHost: example.com:443\r\n" + auth + "\r\n").toByteArray())
    }

    private fun header(socket: Socket): String {
        val stream = socket.getInputStream()
        val bytes = ByteArrayOutputStream()
        while (bytes.size() < 8192) {
            val next = stream.read()
            if (next < 0) throw EOFException()
            bytes.write(next)
            if (next == 10 && bytes.toString("US-ASCII").endsWith("\r\n\r\n")) return bytes.toString("US-ASCII")
        }
        throw IllegalStateException("HTTP response headers were too long")
    }

    private fun exchange(socket: Socket, text: String) {
        val payload = text.toByteArray()
        socket.getOutputStream().write(payload)
        assertArrayEquals(payload, read(socket, payload.size))
    }

    private inner class EchoProxy(private val http: Boolean) : Closeable {
        private val server = ServerSocket(0, 4, InetAddress.getByName("127.0.0.1"))
        private val executor = Executors.newCachedThreadPool()
        val port: Int get() = server.localPort

        init {
            executor.execute {
                while (!server.isClosed) {
                    val client = try { server.accept() } catch (_: SocketException) { break }
                    executor.execute { client.use { echo(it) } }
                }
            }
        }

        private fun echo(socket: Socket) = runCatching {
            socket.soTimeout = 5000
            val input = DataInputStream(socket.getInputStream())
            val output = socket.getOutputStream()
            if (http) {
                check(header(socket).startsWith("CONNECT example.com:443 HTTP/1.1\r\n"))
                output.write("HTTP/1.1 200 Connection Established\r\nContent-Length: 0\r\n\r\n".toByteArray(Charsets.US_ASCII))
            } else {
                check(input.readUnsignedByte() == 5)
                input.readFully(ByteArray(input.readUnsignedByte()))
                output.write(byteArrayOf(5, 0))
                check(input.readUnsignedByte() == 5 && input.readUnsignedByte() == 1 && input.readUnsignedByte() == 0)
                val size = when (input.readUnsignedByte()) { 1 -> 4; 3 -> input.readUnsignedByte(); 4 -> 16; else -> error("Invalid address type") }
                input.readFully(ByteArray(size))
                input.readUnsignedShort()
                output.write(byteArrayOf(5, 0, 0, 1, 127, 0, 0, 1, 0, 0))
            }
            val buffer = ByteArray(1024)
            while (true) {
                val count = input.read(buffer)
                if (count < 0) break
                output.write(buffer, 0, count)
            }
        }

        override fun close() {
            server.close()
            executor.shutdown()
        }
    }
}
