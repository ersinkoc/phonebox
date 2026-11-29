package net.oxog.phonebox.deskpanel.pocketbox.http;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicBoolean;

/** Bounded loopback transport: one request per connection, no chunked or ambiguous input. */
public final class LocalHttpServer implements Closeable {
    public interface Handler { Response handle(Request request) throws Exception; }
    private final Handler handler;
    private final int requestedPort;
    private final AtomicBoolean running = new AtomicBoolean();
    private final Set<Socket> clients = Collections.newSetFromMap(new ConcurrentHashMap<Socket, Boolean>());
    private volatile ServerSocket listener;
    private ThreadPoolExecutor workers;
    private ScheduledThreadPoolExecutor deadlines;
    private volatile int port;

    public LocalHttpServer(int port, Handler handler) {
        if (port < 0 || port > 65535 || handler == null) throw new IllegalArgumentException();
        requestedPort = port; this.handler = handler;
    }
    public synchronized void start() throws IOException {
        if (running.get()) return;
        ServerSocket socket = new ServerSocket();
        try {
            socket.setReuseAddress(true);
            socket.bind(new InetSocketAddress(InetAddress.getByAddress(new byte[]{127,0,0,1}), requestedPort), 16);
        } catch (IOException failure) { socket.close(); throw failure; }
        listener = socket; port = socket.getLocalPort();
        ThreadFactory factory = task -> {
            Thread thread = new Thread(task, "pocketbox-http"); thread.setDaemon(true); return thread;
        };
        workers = new ThreadPoolExecutor(2,4,30,TimeUnit.SECONDS,
                new ArrayBlockingQueue<Runnable>(16),factory,new ThreadPoolExecutor.AbortPolicy());
        workers.allowCoreThreadTimeOut(true);
        deadlines = new ScheduledThreadPoolExecutor(1,factory);
        deadlines.setRemoveOnCancelPolicy(true);
        running.set(true);
        factory.newThread(this::accept).start();
    }
    public int port() { return port; }
    public boolean isRunning() { return running.get(); }
    private void accept() {
        while (running.get()) {
            try {
                Socket client = listener.accept();
                synchronized (this) {
                    if (!running.get()) { quietlyClose(client); continue; }
                    clients.add(client); client.setSoTimeout(5000);
                    ScheduledFuture<?> deadline = deadlines.schedule(() -> quietlyClose(client),5,TimeUnit.SECONDS);
                    try { workers.execute(() -> serve(client,deadline)); }
                    catch (RejectedExecutionException full) {
                        deadline.cancel(false);
                        try { write(client.getOutputStream(),Response.text(503,"Server busy")); } catch (IOException ignored) {}
                        clients.remove(client); quietlyClose(client);
                    }
                }
            } catch (IOException failure) { if (running.get()) close(); }
        }
    }
    private void serve(Socket client, ScheduledFuture<?> headerDeadline) {
        ScheduledFuture<?> responseDeadline = null;
        Response response = null;
        boolean started = false, sent = false;
        try {
            Request request = read(new BufferedInputStream(client.getInputStream(),8192));
            headerDeadline.cancel(false);
            responseDeadline = deadlines.schedule(() -> quietlyClose(client),45,TimeUnit.SECONDS);
            response = validOrigin(request) ? handler.handle(request) : Response.text(403,"Forbidden");
            if (response == null) response = Response.text(404,"Not found");
            started = true; write(client.getOutputStream(),response); sent = true;
        } catch (HttpError error) {
            if (!started) try { write(client.getOutputStream(),Response.text(error.status,error.getMessage())); } catch (IOException ignored) {}
        } catch (SocketTimeoutException timeout) {
            if (!started) try { write(client.getOutputStream(),Response.text(408,"Request timeout")); } catch (IOException ignored) {}
        } catch (Exception failure) {
            // Do not disclose or log request targets, credentials or exception details.
            if (!started) try { write(client.getOutputStream(),Response.text(500,"Request failed")); } catch (IOException ignored) {}
        } finally {
            headerDeadline.cancel(false);
            if (responseDeadline != null) responseDeadline.cancel(false);
            if (response != null) quietlyClose(response.body);
            clients.remove(client); quietlyClose(client);
            if (sent && response.afterSend != null) try { response.afterSend.run(); } catch (RuntimeException ignored) {}
        }
    }
    private boolean validOrigin(Request request) {
        String host = request.header("host").toLowerCase(Locale.ROOT);
        if (!(host.equals("127.0.0.1:"+port) || host.equals("localhost:"+port))) return false;
        String origin = request.header("origin");
        if (!origin.isEmpty() && !origin.equals("http://"+host)) return false;
        String site = request.header("sec-fetch-site");
        return site.isEmpty() || site.equals("same-origin") || site.equals("none");
    }
    private static Request read(InputStream input) throws IOException {
        String line = line(input,16384,414);
        String[] start = line.split(" ",-1);
        if (start.length != 3 || !start[0].matches("[A-Z]{1,16}") ||
                !start[1].startsWith("/") || start[1].startsWith("//") || start[1].contains("#") ||
                !(start[2].equals("HTTP/1.1") || start[2].equals("HTTP/1.0"))) throw new HttpError(400,"Invalid request");
        Map<String,String> headers = new HashMap<>();
        int bytes = line.length()+2, count = 0;
        while (!(line = line(input,8192,431)).isEmpty()) {
            bytes += line.length()+2;
            if (bytes > 32768 || ++count > 64) throw new HttpError(431,"Headers too large");
            int colon = line.indexOf(':');
            if (colon <= 0) throw new HttpError(400,"Invalid header");
            String name = line.substring(0,colon);
            if (!name.matches("[A-Za-z0-9!#$%&'*+.^_|~-]+")) throw new HttpError(400,"Invalid header");
            name = name.toLowerCase(Locale.ROOT);
            if (headers.put(name,line.substring(colon+1).trim()) != null) throw new HttpError(400,"Duplicate header");
        }
        if (headers.containsKey("transfer-encoding")) throw new HttpError(headers.containsKey("content-length")?400:501,"Unsupported framing");
        if (headers.containsKey("expect")) throw new HttpError(417,"Unsupported expectation");
        int length = 0;
        if (headers.containsKey("content-length")) {
            String value = headers.get("content-length");
            if (!value.matches("[0-9]{1,9}")) throw new HttpError(400,"Invalid length");
            long parsed = Long.parseLong(value);
            if (parsed > 1024) throw new HttpError(413,"Body too large");
            length = (int)parsed;
        }
        if ((start[0].equals("GET") || start[0].equals("HEAD")) && length != 0) throw new HttpError(400,"Unexpected body");
        byte[] body = new byte[length];
        for (int at = 0; at < length;) {
            int n = input.read(body,at,length-at);
            if (n < 0) throw new HttpError(400,"Incomplete body");
            at += n;
        }
        return new Request(start[0],start[1],headers,body);
    }
    private static String line(InputStream input, int maximum, int status) throws IOException {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        while (true) {
            int c = input.read();
            if (c < 0) throw new HttpError(400,"Incomplete headers");
            if (c == '\r') {
                if (input.read() != '\n') throw new HttpError(400,"Invalid line ending");
                return buffer.toString("US-ASCII");
            }
            if ((c < 32 && c != '\t') || c > 126) throw new HttpError(400,"Invalid header character");
            if (buffer.size() >= maximum) throw new HttpError(status,"Request too large");
            buffer.write(c);
        }
    }
    private static void write(OutputStream raw, Response response) throws IOException {
        OutputStream output = new BufferedOutputStream(raw,8192);
        String reason;
        switch (response.status) {
            case 200: reason="OK"; break; case 302: reason="Found"; break;
            case 400: reason="Bad Request"; break; case 401: reason="Unauthorized"; break;
            case 403: reason="Forbidden"; break; case 404: reason="Not Found"; break;
            case 405: reason="Method Not Allowed"; break; case 408: reason="Request Timeout"; break;
            case 413: reason="Payload Too Large"; break; case 414: reason="URI Too Long"; break;
            case 417: reason="Expectation Failed"; break; case 429: reason="Too Many Requests"; break;
            case 431: reason="Request Header Fields Too Large"; break; case 501: reason="Not Implemented"; break;
            case 503: reason="Service Unavailable"; break; default: reason="Internal Server Error";
        }
        StringBuilder header = new StringBuilder("HTTP/1.1 "+response.status+" "+reason+"\r\n");
        header.append("Connection: close\r\nContent-Type: ").append(response.type)
                .append("\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n")
                .append("X-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\n");
        for (Map.Entry<String,String> entry:response.headers.entrySet()) {
            if (!entry.getKey().matches("[A-Za-z0-9-]+") || entry.getValue().contains("\r") || entry.getValue().contains("\n")) throw new IOException("Invalid response header");
            header.append(entry.getKey()).append(": ").append(entry.getValue()).append("\r\n");
        }
        output.write(header.append("\r\n").toString().getBytes(StandardCharsets.US_ASCII));
        byte[] buffer = new byte[8192];
        for (int n; (n=response.body.read(buffer))>=0;) output.write(buffer,0,n);
        output.flush();
    }
    @Override public synchronized void close() {
        running.set(false); quietlyClose(listener);
        for (Socket client:clients) quietlyClose(client);
        clients.clear();
        if (workers != null) workers.shutdownNow();
        if (deadlines != null) deadlines.shutdownNow();
    }
    private static void quietlyClose(Closeable value) { if (value != null) try { value.close(); } catch (IOException ignored) {} }
    private static final class HttpError extends IOException {
        final int status;
        HttpError(int status,String message) { super(message); this.status=status; }
    }
    public static final class Request {
        public final String method,target,path;
        public final byte[] body;
        public final Map<String,String> headers;
        private Request(String method,String target,Map<String,String> headers,byte[] body) {
            this.method=method; this.target=target;
            int question=target.indexOf('?'); path=question<0?target:target.substring(0,question);
            this.headers=Collections.unmodifiableMap(headers); this.body=body;
        }
        public String header(String name) { String value=headers.get(name); return value==null?"":value; }
    }
    public static final class Response {
        public final int status;
        public final String type;
        public final InputStream body;
        private final Map<String,String> headers=new LinkedHashMap<>();
        private Runnable afterSend;
        public Response(int status,String type,InputStream body) {
            if (status<100 || status>599 || type.contains("\r") || type.contains("\n")) throw new IllegalArgumentException();
            this.status=status; this.type=type; this.body=body;
        }
        public static Response text(int status,String text) { return text(status,"text/plain; charset=utf-8",text); }
        public static Response text(int status,String type,String text) { return new Response(status,type,new ByteArrayInputStream(text.getBytes(StandardCharsets.UTF_8))); }
        public Response header(String name,String value) { headers.put(name,value); return this; }
        public Response afterSend(Runnable action) { afterSend=action; return this; }
    }
}
