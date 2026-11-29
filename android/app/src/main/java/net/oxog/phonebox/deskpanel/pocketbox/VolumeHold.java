package net.oxog.phonebox.deskpanel.pocketbox;

/** Measures one press and permits one toggle even when a release reaches the UI before a delayed timer. */
public final class VolumeHold {
    private long deadline = -1;
    private boolean toggled;

    public void begin(long now, int durationMs) {
        deadline = now + durationMs;
        toggled = false;
    }

    public long remaining(long now) {
        return Math.max(0, deadline - now);
    }

    public boolean takeToggle(long now) {
        if (deadline < 0 || now < deadline || toggled) return false;
        toggled = true;
        return true;
    }

    public boolean toggled() { return toggled; }

    public void clear() {
        deadline = -1;
        toggled = false;
    }
}
