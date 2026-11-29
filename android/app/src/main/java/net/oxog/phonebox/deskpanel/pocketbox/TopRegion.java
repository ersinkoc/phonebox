package net.oxog.phonebox.deskpanel.pocketbox;
/** Proportional coordinates follow rotation/resizing and leave an on-screen exit region. */
public final class TopRegion {
    private TopRegion() {}
    public static boolean contains(float y,float height,float fraction) {
        return !Float.isNaN(y) && !Float.isInfinite(y) && height>0 && fraction>0 && fraction<=0.9f &&
                y>=0 && y<height*fraction;
    }
}
