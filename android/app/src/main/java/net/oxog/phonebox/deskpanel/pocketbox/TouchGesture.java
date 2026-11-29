package net.oxog.phonebox.deskpanel.pocketbox;
/** Keeps ignored gestures blocked until their final UP/CANCEL, including after an unlock. */
public final class TouchGesture {
    public enum Decision { FORWARD, BLOCK, CANCEL_AND_BLOCK }
    private boolean blocked,forwarded;
    public Decision update(boolean down,boolean end,boolean protectedPointer) {
        if (down) { blocked=protectedPointer; forwarded=!blocked; }
        Decision decision;
        if (blocked) decision=Decision.BLOCK;
        else if (protectedPointer && forwarded) { blocked=true; forwarded=false; decision=Decision.CANCEL_AND_BLOCK; }
        else if (protectedPointer) { blocked=true; decision=Decision.BLOCK; }
        else { if (!end) forwarded=true; decision=Decision.FORWARD; }
        if (end) { blocked=false; forwarded=false; }
        return decision;
    }
    public void reset() { blocked=false; forwarded=false; }
}
