package net.oxog.phonebox.deskpanel.pocketbox.http;

import java.security.MessageDigest;
import java.security.SecureRandom;
import java.nio.charset.StandardCharsets;
import java.util.*;

/** Runtime-only browser credentials: single-use pairing codes and bounded, expiring sessions. */
public final class BrowserSessions {
    public interface Clock { long now(); }
    public enum Result { ACCEPTED, INVALID, LOCKED }
    public static final class Login {
        public final Result result; public final String token;
        Login(Result result,String token) { this.result=result; this.token=token; }
    }
    private static final long CODE_MS=120000, IDLE_MS=900000, MAX_MS=14400000;
    private final SecureRandom random=new SecureRandom();
    private final Clock clock;
    private final String owner=token();
    private final LinkedHashMap<String,Session> sessions=new LinkedHashMap<>();
    private String code;
    private long codeUntil,blockedUntil=Long.MIN_VALUE;
    private int failures;
    public BrowserSessions() { this(() -> System.nanoTime()/1000000); }
    public BrowserSessions(Clock clock) { this.clock=clock; }
    public String ownerToken() { return owner; }
    public synchronized String pairingCode() {
        code=String.format(Locale.ROOT,"%06d",random.nextInt(1000000));
        codeUntil=clock.now()+CODE_MS; failures=0; blockedUntil=Long.MIN_VALUE;
        return code;
    }
    public synchronized Login login(String given) {
        long now=clock.now();
        if (now<blockedUntil) return new Login(Result.LOCKED,null);
        if (code==null || now>=codeUntil || given==null || !given.matches("[0-9]{6}") || !equal(code,given)) {
            if (++failures>=5) { blockedUntil=now+60000; code=null; return new Login(Result.LOCKED,null); }
            return new Login(Result.INVALID,null);
        }
        code=null; failures=0; prune(now);
        if (sessions.size()>=8) sessions.remove(sessions.keySet().iterator().next());
        String token=token(); sessions.put(token,new Session(now));
        return new Login(Result.ACCEPTED,token);
    }
    public synchronized boolean authorize(String authorization,String cookie) {
        if (authorization!=null && authorization.startsWith("Bearer ") && equal(owner,authorization.substring(7))) return true;
        String token=cookieToken(cookie); if (token==null) return false;
        long now=clock.now(); prune(now);
        Session session=sessions.get(token); if (session==null) return false;
        session.last=now; return true;
    }
    public synchronized void logout(String cookie) {
        String token=cookieToken(cookie); if (token!=null) sessions.remove(token);
    }
    public synchronized void clear() { sessions.clear(); code=null; }
    private void prune(long now) {
        Iterator<Session> iterator=sessions.values().iterator();
        while (iterator.hasNext()) {
            Session session=iterator.next();
            if (now-session.last>=IDLE_MS || now-session.created>=MAX_MS) iterator.remove();
        }
    }
    private static String cookieToken(String cookie) {
        if (cookie==null) return null;
        String found=null;
        for (String part:cookie.split(";")) {
            String value=part.trim();
            if (!value.startsWith("pb-admin=")) continue;
            if (found!=null) return null;
            found=value.substring(9);
        }
        return found!=null && found.matches("[0-9a-f]{64}")?found:null;
    }
    private String token() {
        byte[] bytes=new byte[32]; random.nextBytes(bytes);
        char[] hex="0123456789abcdef".toCharArray(),output=new char[64];
        for (int i=0;i<bytes.length;i++) { output[i*2]=hex[(bytes[i]&255)>>>4]; output[i*2+1]=hex[bytes[i]&15]; }
        return new String(output);
    }
    private static boolean equal(String expected,String given) {
        return given!=null && expected.length()==given.length() &&
                MessageDigest.isEqual(expected.getBytes(StandardCharsets.US_ASCII),given.getBytes(StandardCharsets.US_ASCII));
    }
    private static final class Session {
        final long created; long last;
        Session(long now) { created=now; last=now; }
    }
}
