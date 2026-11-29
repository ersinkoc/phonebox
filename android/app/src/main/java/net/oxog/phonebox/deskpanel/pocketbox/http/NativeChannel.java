package net.oxog.phonebox.deskpanel.pocketbox.http;

import java.nio.charset.StandardCharsets;
import java.security.*;
import java.util.*;
import javax.crypto.Mac;
import javax.crypto.spec.SecretKeySpec;

/** Mutual loopback identity with bounded replay tracking; the owner's secret is never sent. */
public final class NativeChannel {
    public interface Clock { long now(); }
    private final byte[] key;
    private final Clock clock;
    private final LinkedHashMap<String,Long> seen = new LinkedHashMap<>();
    private static final SecureRandom RANDOM = new SecureRandom();
    public NativeChannel(String secret) { this(secret, () -> System.nanoTime()/1000000); }
    public NativeChannel(String secret,Clock clock) {
        if (secret == null || !secret.matches("[0-9a-f]{64}") || clock == null) throw new IllegalArgumentException();
        key = secret.getBytes(StandardCharsets.US_ASCII); this.clock = clock;
    }
    public String nonce() {
        byte[] bytes = new byte[16]; RANDOM.nextBytes(bytes);
        return clock.now()+":"+hex(bytes);
    }
    public String requestMac(String method,String target,String nonce,byte[] body) {
        return sign("request\n"+method+"\n"+target+"\n"+nonce+"\n"+digest(body));
    }
    public synchronized boolean validRequest(String method,String target,String nonce,String given,byte[] body) {
        if (nonce == null || !nonce.matches("-?[0-9]{1,19}:[0-9a-f]{32}") ||
                !equal(requestMac(method,target,nonce,body),given)) return false;
        long now = clock.now(), issued;
        try { issued = Long.parseLong(nonce.substring(0,nonce.indexOf(':'))); }
        catch (NumberFormatException invalid) { return false; }
        if (issued > now || issued < now-60000) return false;
        Iterator<Map.Entry<String,Long>> entries = seen.entrySet().iterator();
        while (entries.hasNext()) if (now-entries.next().getValue()>60000) entries.remove();
        if (seen.containsKey(nonce) || seen.size()>=1024) return false;
        seen.put(nonce,now);
        return true;
    }
    public String responseMac(String method,String target,String nonce,int status) {
        return sign("response\n"+method+"\n"+target+"\n"+nonce+"\n"+status);
    }
    public boolean validResponse(String method,String target,String nonce,int status,String given) {
        return equal(responseMac(method,target,nonce,status),given);
    }
    private String sign(String message) {
        try {
            Mac mac = Mac.getInstance("HmacSHA256");
            mac.init(new SecretKeySpec(key,"HmacSHA256"));
            return hex(mac.doFinal(message.getBytes(StandardCharsets.UTF_8)));
        } catch (GeneralSecurityException unavailable) { throw new IllegalStateException("Authentication unavailable"); }
    }
    private static String digest(byte[] value) {
        try { return hex(MessageDigest.getInstance("SHA-256").digest(value)); }
        catch (GeneralSecurityException unavailable) { throw new IllegalStateException("Authentication unavailable"); }
    }
    private static boolean equal(String expected,String given) {
        return given != null && given.matches("[0-9a-f]{64}") &&
                MessageDigest.isEqual(expected.getBytes(StandardCharsets.US_ASCII),given.getBytes(StandardCharsets.US_ASCII));
    }
    private static String hex(byte[] value) {
        char[] digits="0123456789abcdef".toCharArray(),output=new char[value.length*2];
        for (int i=0;i<value.length;i++) { output[i*2]=digits[(value[i]&255)>>>4]; output[i*2+1]=digits[value[i]&15]; }
        return new String(output);
    }
}
