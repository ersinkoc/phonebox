package net.oxog.phonebox.deskpanel

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** The headset's call link while the panel is in the background: kept while the agent wants it, ended otherwise. */
class HeadsetLinkCheckTest {
    @Test
    fun theLinkIsWantedOnlyForThisPhonesLiveUnmutedMic() {
        assertTrue(HeadsetLinkCheck.wanted(bluetooth = true, state = "live", muted = false))
        assertTrue(HeadsetLinkCheck.wanted(bluetooth = true, state = "connecting", muted = false))
        assertFalse(HeadsetLinkCheck.wanted(bluetooth = true, state = "live", muted = true)) // muted on the computer
        assertFalse(HeadsetLinkCheck.wanted(bluetooth = true, state = "off", muted = false)) // stopped
        assertFalse(HeadsetLinkCheck.wanted(bluetooth = true, state = null, muted = false)) // the mic is switched off
        assertFalse(HeadsetLinkCheck.wanted(bluetooth = false, state = "live", muted = false)) // another phone, or no Bluetooth option
    }

    @Test
    fun anAnswerDecidesAtOnce() {
        assertFalse(HeadsetLinkCheck.ends(wanted = true, nowMs = 600_000, lastAnswerMs = 0)) // a recording goes on with the panel hidden
        assertTrue(HeadsetLinkCheck.ends(wanted = false, nowMs = 15_000, lastAnswerMs = 15_000))
    }

    @Test
    fun noAnswerEndsTheLinkOnlyAfterAboutAMinute() {
        assertFalse(HeadsetLinkCheck.ends(wanted = null, nowMs = 59_999, lastAnswerMs = 0)) // a moment without the computer
        assertTrue(HeadsetLinkCheck.ends(wanted = null, nowMs = 60_000, lastAnswerMs = 0)) // nothing can record over adb now
    }
}
