package net.oxog.phonebox.deskpanel.pocketbox;
/** The OS free space is authoritative; all accounting uses exact integer bytes. */
public final class StorageReserve {
    public static final long BYTES=3L*1024*1024*1024;
    private StorageReserve() {}
    public static long writableBytes(long available) { return available<=BYTES?0:available-BYTES; }
    public static boolean canWrite(long available,long requested,long inFlight) {
        return requested>=0 && inFlight>=0 && inFlight<=writableBytes(available) &&
                requested<=writableBytes(available)-inFlight;
    }
}
