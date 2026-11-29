package pocketbox.tests;

import net.oxog.phonebox.deskpanel.pocketbox.*;
import net.oxog.phonebox.deskpanel.pocketbox.http.*;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;

public final class FoundationChecks {
    private static int checks;
    private static void check(boolean value,String label) {
        if (!value) throw new AssertionError(label);
        checks++;
    }
    private static String request(int port,String data) throws Exception {
        try (Socket socket=new Socket()) {
            socket.connect(new InetSocketAddress(InetAddress.getByAddress(new byte[]{127,0,0,1}),port),2000);
            socket.setSoTimeout(3000);
            socket.getOutputStream().write(data.getBytes(StandardCharsets.UTF_8));
            socket.shutdownOutput();
            return new String(socket.getInputStream().readAllBytes(),StandardCharsets.UTF_8);
        }
    }
    private static int status(String response) { return Integer.parseInt(response.split(" ",3)[1]); }
    private static void status(int port,String request,int expected,String label) throws Exception {
        check(status(request(port,request))==expected,label);
    }
    private static void sessions() {
        long[] clock={1000};
        BrowserSessions sessions=new BrowserSessions(() -> clock[0]);
        check(!sessions.authorize("Bearer incorrect",""),"unknown bearer denied");
        check(sessions.authorize("Bearer "+sessions.ownerToken(),""),"native owner authenticated");
        String code=sessions.pairingCode();
        BrowserSessions.Login login=sessions.login(code);
        check(login.result==BrowserSessions.Result.ACCEPTED,"pairing succeeds");
        String cookie="pb-admin="+login.token;
        check(sessions.authorize("",cookie),"browser cookie authenticated");
        check(!sessions.authorize("",cookie+"; "+cookie),"ambiguous cookie rejected");
        check(sessions.login(code).result!=BrowserSessions.Result.ACCEPTED,"pair code single use");
        sessions.logout(cookie);
        check(!sessions.authorize("",cookie),"logout revokes cookie");

        code=sessions.pairingCode(); clock[0]+=120000;
        check(sessions.login(code).result!=BrowserSessions.Result.ACCEPTED,"pair code expires after two minutes");
        code=sessions.pairingCode();
        for (int i=0;i<5;i++) login=sessions.login("invalid");
        check(login.result==BrowserSessions.Result.LOCKED,"failed login attempts bounded");
        check(sessions.login(code).result==BrowserSessions.Result.LOCKED,"locked code cannot authenticate");
        code=sessions.pairingCode(); login=sessions.login(code); cookie="pb-admin="+login.token;
        clock[0]+=900000;
        check(!sessions.authorize("",cookie),"idle session expires");
        code=sessions.pairingCode(); login=sessions.login(code); cookie="pb-admin="+login.token;
        for (int i=0;i<23;i++) {
            clock[0]+=600000;
            check(sessions.authorize("",cookie),"active session retained before hard expiry");
        }
        clock[0]+=600000;
        check(!sessions.authorize("",cookie),"hard session expiry despite traffic");
        List<String> tokens=new ArrayList<>();
        for (int i=0;i<9;i++) tokens.add(sessions.login(sessions.pairingCode()).token);
        check(!sessions.authorize("","pb-admin="+tokens.get(0)),"browser session capacity bounded");
        check(sessions.authorize("","pb-admin="+tokens.get(8)),"newest session retained");
        sessions.clear();
        check(!sessions.authorize("","pb-admin="+tokens.get(8)),"server shutdown invalidates browser sessions");
    }
    private static void nativeChannel() {
        NativeChannel channel=new NativeChannel("a".repeat(64));
        NativeChannel other=new NativeChannel("b".repeat(64));
        String nonce=channel.nonce();
        byte[] body="payload".getBytes(StandardCharsets.UTF_8);
        String proof=channel.requestMac("POST","/api/test",nonce,body);
        check(channel.validRequest("POST","/api/test",nonce,proof,body),"native request authenticated");
        check(!channel.validRequest("POST","/api/test",nonce,proof,body),"same signed request cannot be replayed");
        check(!other.validRequest("POST","/api/test",nonce,proof,body),"different server key cannot impersonate owner");
        check(!channel.validRequest("GET","/api/test",nonce,proof,body),"request method authenticated");
        check(!channel.validRequest("POST","/api/other",nonce,proof,body),"request target authenticated");
        check(!channel.validRequest("POST","/api/test",channel.nonce(),proof,body),"fresh nonce prevents replay across requests");
        check(!channel.validRequest("POST","/api/test",nonce,proof,new byte[0]),"request body authenticated");
        String response=channel.responseMac("POST","/api/test",nonce,200);
        check(channel.validResponse("POST","/api/test",nonce,200,response),"loopback server identity proven");
        check(!channel.validResponse("POST","/api/test",nonce,500,response),"response status authenticated");
        check(!channel.validResponse("POST","/api/test",nonce,200,proof),"request proof cannot impersonate response proof");
        check(!channel.validResponse("POST","/api/test",channel.nonce(),200,response),"response replay denied");
        long[] time={1000};
        NativeChannel expiring=new NativeChannel("c".repeat(64), () -> time[0]);
        String old=expiring.nonce(), signed=expiring.requestMac("GET","/",old,new byte[0]);
        time[0]+=60001;
        check(!expiring.validRequest("GET","/",old,signed,new byte[0]),"stale native request expires");
        for (int i=0;i<1024;i++) {
            String fresh=expiring.nonce();
            check(expiring.validRequest("GET","/",fresh,expiring.requestMac("GET","/",fresh,new byte[0]),new byte[0]),"native replay cache capacity");
        }
        String over=expiring.nonce();
        check(!expiring.validRequest("GET","/",over,expiring.requestMac("GET","/",over,new byte[0]),new byte[0]),"native replay cache has bounded capacity");
    }
    private static void pathsAndStorage() {
        check("index.html".equals(AssetPaths.resolve("/")),"root serves shared panel");
        check("widgets/helpers.js".equals(AssetPaths.resolve("/assets/www/widgets/helpers.js")),"nested widget asset allowed");
        for (String value:Arrays.asList("/../secret","/assets/www/../secret","/%2e%2e/secret","/%252e%252e/secret",
                "//other/secret","/assets/www/a\\b","/assets/www/widgets/a/b.js"))
            check(AssetPaths.resolve(value)==null,"unsafe asset path denied");
        long reserve=StorageReserve.BYTES;
        check(reserve==3221225472L,"reserve exactly three GiB");
        check(StorageReserve.writableBytes(reserve-1)==0,"below reserve has no headroom");
        check(StorageReserve.writableBytes(reserve)==0,"reserve cannot be allocated");
        check(StorageReserve.canWrite(reserve+10,10,0),"exact safe write accepted");
        check(!StorageReserve.canWrite(reserve+10,11,0),"write consuming reserve rejected");
        check(!StorageReserve.canWrite(reserve+10,5,6),"inflight writes reserved");
        check(!StorageReserve.canWrite(Long.MAX_VALUE,Long.MAX_VALUE,1),"large values cannot overflow budget");
        check(!StorageReserve.canWrite(reserve+10,-1,0),"negative write rejected");
    }
    private static void gestures() {
        check(TopRegion.contains(0,1000,.2f),"top boundary protected");
        check(TopRegion.contains(199,1000,.2f),"inside bottom edge protected");
        check(!TopRegion.contains(200,1000,.2f),"bottom edge remains interactive");
        check(TopRegion.contains(99,500,.2f),"region follows resized viewport");
        check(!TopRegion.contains(100,500,.2f),"resized boundary respected");
        check(!TopRegion.contains(Float.NaN,1000,.2f),"invalid pointer not interpreted as protected");
        VolumeHold hold = new VolumeHold();
        hold.begin(1000, 3000);
        check(!hold.takeToggle(3999) && hold.remaining(3999) == 1, "a short volume press stays short");
        check(hold.takeToggle(4000) && hold.toggled(), "three-second hold toggles");
        check(!hold.takeToggle(4200), "timer and release cannot both toggle");
        hold.clear();
        check(!hold.takeToggle(5000) && !hold.toggled(), "pause cancels the press");
        hold.begin(6000, 3000);
        check(hold.takeToggle(9250), "release past the deadline toggles even if the timer was delayed");
        TouchGesture gesture=new TouchGesture();
        check(gesture.update(true,false,true)==TouchGesture.Decision.BLOCK,"gesture beginning inside blocked");
        check(gesture.update(false,false,false)==TouchGesture.Decision.BLOCK,"blocked gesture cannot escape region");
        check(gesture.update(false,true,false)==TouchGesture.Decision.BLOCK,"blocked up never reaches WebView");
        check(gesture.update(true,false,false)==TouchGesture.Decision.FORWARD,"outside gesture works");
        check(gesture.update(false,false,true)==TouchGesture.Decision.CANCEL_AND_BLOCK,"crossing cancels forwarded gesture");
        check(gesture.update(false,false,false)==TouchGesture.Decision.BLOCK,"crossed gesture stays canceled after unlock");
        check(gesture.update(false,true,false)==TouchGesture.Decision.BLOCK,"canceled final up blocked");
        check(gesture.update(true,false,false)==TouchGesture.Decision.FORWARD,"new gesture works after unlock");
        check(gesture.update(false,true,false)==TouchGesture.Decision.FORWARD,"outside gesture ends normally");
    }
    private static void transport() throws Exception {
        BrowserSessions sessions=new BrowserSessions();
        try (LocalHttpServer server=new LocalHttpServer(0,request -> {
            if (!sessions.authorize(request.header("authorization"),request.header("cookie")))
                return LocalHttpServer.Response.text(401,"Authentication required");
            if (request.path.equals("/error")) throw new IllegalStateException("never-display-secret");
            if (request.path.equals("/body")) return LocalHttpServer.Response.text(200,new String(request.body,StandardCharsets.UTF_8));
            if (AssetPaths.resolve(request.path)==null) return LocalHttpServer.Response.text(404,"Not found");
            return LocalHttpServer.Response.text(200,"shared bundle");
        })) {
            server.start();
            int port=server.port();
            String host="Host: 127.0.0.1:"+port+"\r\n";
            String auth="Authorization: Bearer "+sessions.ownerToken()+"\r\n";
            status(port,"GET /index.html HTTP/1.1\r\n"+host+"\r\n",401,"unauthenticated transport denied");
            String normal="GET /index.html HTTP/1.1\r\n"+host+auth;
            String response=request(port,normal+"\r\n");
            check(status(response)==200 && response.endsWith("shared bundle"),"authenticated asset streamed");
            check(response.contains("Connection: close"),"connections close after single request");
            status(port,"GET / HTTP/1.1\r\nHost: attacker.example\r\n"+auth+"\r\n",403,"untrusted Host denied");
            status(port,normal+"Origin: https://attacker.example\r\n\r\n",403,"foreign Origin denied");
            status(port,normal+"Origin: http://127.0.0.1:"+port+"\r\n\r\n",200,"own Origin accepted");
            status(port,normal+"Sec-Fetch-Site: cross-site\r\n\r\n",403,"cross-site request denied");
            status(port,normal+host+"\r\n",400,"duplicate Host denied");
            status(port,normal+"Content-Length: 0\r\ncontent-length: 0\r\n\r\n",400,"ambiguous length denied");
            status(port,normal+"Transfer-Encoding: chunked\r\nContent-Length: 0\r\n\r\n",400,"mixed framing denied");
            status(port,normal+"Transfer-Encoding: chunked\r\n\r\n",501,"chunked requests unsupported");
            status(port,normal+"Expect: 100-continue\r\n\r\n",417,"unsupported expectation rejected");
            status(port,normal+"Content-Length: -1\r\n\r\n",400,"negative body length rejected");
            status(port,"POST /body HTTP/1.1\r\n"+host+auth+"Content-Length: 1025\r\n\r\n",413,"oversized body rejected before reading");
            status(port,"POST /body HTTP/1.1\r\n"+host+auth+"Content-Length: 2\r\n\r\nx",400,"incomplete body rejected");
            response=request(port,"POST /body HTTP/1.1\r\n"+host+auth+"Content-Length: 2\r\n\r\né");
            check(status(response)==200 && response.endsWith("é"),"body length counts UTF-8 bytes");
            status(port,"GET https://attacker.example/ HTTP/1.1\r\n"+host+auth+"\r\n",400,"absolute request target rejected");
            status(port,"GET / HTTP/1.1\n"+host+auth+"\r\n",400,"bare LF rejected");
            status(port,"GET /"+"x".repeat(16385)+" HTTP/1.1\r\n"+host+auth+"\r\n",414,"request line bounded");
            status(port,normal+"X-Test: "+"x".repeat(8193)+"\r\n\r\n",431,"header line bounded");
            status(port,"GET /%2e%2e/private HTTP/1.1\r\n"+host+auth+"\r\n",404,"encoded traversal denied by actual resolver");
            response=request(port,"GET /error HTTP/1.1\r\n"+host+auth+"\r\n");
            check(status(response)==500 && !response.contains("never-display-secret"),"exceptions do not leak details");
            response=request(port,normal+"\r\n"+normal+"\r\n");
            check(response.indexOf("HTTP/1.1",1)<0,"pipelined second request not processed");
            try (LocalHttpServer conflicting=new LocalHttpServer(port,r -> LocalHttpServer.Response.text(200,"unused"))) {
                boolean failed=false;
                try { conflicting.start(); } catch (IOException expected) { failed=true; }
                check(failed && !conflicting.isRunning(),"bind conflict is reported, not optimistic success");
            }
            server.close();
            check(!server.isRunning(),"shutdown clears actual running state");
        }
        CountDownLatch entered=new CountDownLatch(4), release=new CountDownLatch(1);
        List<Socket> held=new ArrayList<>();
        try (LocalHttpServer server=new LocalHttpServer(0,r -> {
            entered.countDown();
            release.await(10,TimeUnit.SECONDS);
            return LocalHttpServer.Response.text(200,"done");
        })) {
            server.start();
            try {
                for (int i=0;i<20;i++) {
                    Socket socket=new Socket(InetAddress.getByAddress(new byte[]{127,0,0,1}),server.port());
                    socket.getOutputStream().write(("GET / HTTP/1.1\r\nHost: 127.0.0.1:"+server.port()+"\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
                    held.add(socket);
                }
                check(entered.await(3,TimeUnit.SECONDS),"worker capacity reached deterministically");
                status(server.port(),"GET / HTTP/1.1\r\nHost: 127.0.0.1:"+server.port()+"\r\n\r\n",503,"work queue bounded");
            } finally {
                release.countDown();
                for (Socket socket:held) socket.close();
            }
        }
    }
    public static void main(String[] args) throws Exception {
        sessions(); nativeChannel(); pathsAndStorage(); gestures(); transport();
        System.out.println("PASS: "+checks+" storage, input, session and loopback HTTP checks");
    }
}
