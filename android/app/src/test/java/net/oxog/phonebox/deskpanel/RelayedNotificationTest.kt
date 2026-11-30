package net.oxog.phonebox.deskpanel

import org.junit.Assert.assertEquals
import org.junit.Test

/** WiFiNotify relays another phone's notifications: the Phone notifications widget shows the original app's name. */
class RelayedNotificationTest {
    private val relay = PanelNotifications.RELAY_PKG

    @Test
    fun theTitlePrefixNamesTheAppAndTheSenderPhoneIsNotAnApp() {
        // what WiFiNotify really posts: "Telegram: Mum" with "from <phone>" as the sub text
        assertEquals("Telegram" to "Mum", PanelNotifications.relayed(relay, "WiFiNotify", "Telegram: Mum", "from Phone-1234"))
        assertEquals("WiFiNotify" to "Mum", PanelNotifications.relayed(relay, "WiFiNotify", "Mum", "from Phone-1234"))
        assertEquals("WhatsApp" to "Ali", PanelNotifications.relayed(relay, "WiFiNotify", "Ali", "WhatsApp"))
    }

    @Test
    fun withoutASubTextTheTitlePrefixNamesIt() {
        assertEquals("Telegram" to "Mum", PanelNotifications.relayed(relay, "WiFiNotify", "Telegram: Mum", null))
        assertEquals("WiFiNotify" to "No prefix here", PanelNotifications.relayed(relay, "WiFiNotify", "No prefix here", ""))
    }

    @Test
    fun otherAppsKeepTheirOwnNameAndTitle() {
        assertEquals("WhatsApp" to "Ali: hi", PanelNotifications.relayed("com.whatsapp", "WhatsApp", "Ali: hi", "Group"))
    }

    @Test
    fun theSameIconGetsTheSameId() {
        assertEquals(PanelNotifications.iconId("abc"), PanelNotifications.iconId("abc"))
        assert(PanelNotifications.iconId("abc") != PanelNotifications.iconId("abd"))
    }

    @Test
    fun theRelayJoinsTheListWithoutDroppingTheOthers() {
        assertEquals(setOf("com.android.messaging", relay), BridgePrefs.withRelay(setOf("com.android.messaging")))
        assertEquals(setOf(relay), BridgePrefs.withRelay(setOf(relay)))
    }
}