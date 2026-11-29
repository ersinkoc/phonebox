package net.oxog.phonebox.deskpanel

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Addresses typed in the connection settings, and where the phone looks for the computer on another network. */
class ConnectionAddressTest {
    @Test
    fun typedAddressesAreSplitAndDeduplicated() {
        assertEquals(listOf("192.168.1.20", "desk.lan", "10.0.0.5"),
            AgentLink.parseManualHosts(" 192.168.1.20, desk.lan;10.0.0.5  192.168.1.20 "))
    }

    @Test
    fun emptyTextClearsTheList() {
        assertEquals(emptyList<String>(), AgentLink.parseManualHosts(""))
        assertEquals(emptyList<String>(), AgentLink.parseManualHosts(" , ; "))
    }

    @Test
    fun anythingThatIsNotAnAddressIsRefused() {
        assertNull(AgentLink.parseManualHosts("bad_host"))
        assertNull(AgentLink.parseManualHosts("https://192.168.1.20"))
        assertNull(AgentLink.parseManualHosts("192.168.1.20:8766"))
        assertNull(AgentLink.parseManualHosts("-desk.lan"))
        assertNull(AgentLink.parseManualHosts((1..9).joinToString(",") { "10.0.0.$it" }))
    }

    @Test
    fun hostNamesFollowDnsRules() {
        assertTrue(AgentLink.PairLink.isHostName("upi20.local"))
        assertTrue(AgentLink.PairLink.isHostName("192.168.0.222"))
        assertFalse(AgentLink.PairLink.isHostName("a".repeat(64) + ".lan"))
        assertFalse(AgentLink.PairLink.isHostName("desk..lan"))
    }

    @Test
    fun theSearchCoversThePhonesSubnetButNotThePhone() {
        val c = AgentLink.searchCandidates(listOf("192.168.0.111"), emptyList())
        assertEquals(253, c.size)
        assertFalse("192.168.0.111" in c)
        assertTrue(c.all { it.startsWith("192.168.0.") })
        assertFalse("192.168.0.0" in c || "192.168.0.255" in c)
    }

    @Test
    fun thePairedLastNumberIsTriedFirst() {
        // paired at 10.46.100.147 on another network: on this one, .147 is the best guess
        val c = AgentLink.searchCandidates(listOf("192.168.0.111"), listOf("10.46.100.147"))
        assertEquals("192.168.0.147", c.first())
    }

    @Test
    fun withoutAnIpv4AddressThereIsNothingToSearch() {
        assertEquals(emptyList<String>(), AgentLink.searchCandidates(listOf(""), listOf("192.168.0.222")))
    }
}
