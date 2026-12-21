package io.github.vignesh150606.bluespeaker.engine

import java.io.File
import kotlin.test.*

/** Checks our packets against ones made by shared/make_vectors.py. */
class ProtocolTest {
    private val text = File(System.getProperty("vectors")).readText()
    private fun field(name: String) = Regex("\"$name\": \"([^\"]*)\"").find(text)!!.groupValues[1]
    private fun hex(name: String) = field(name).chunked(2).map { it.toInt(16).toByte() }.toByteArray()
    private val session = Regex("\"session\": (\\d+)").find(text)!!.groupValues[1].toInt()
    private val none = ByteArray(0)

    @Test fun keys() {
        val salt = hex("phoneNonce") + hex("laptopNonce")
        assertContentEquals(hex("keyId"), Protocol.keyId(hex("secret")))
        assertContentEquals(hex("welcomeKey"), Protocol.derive(hex("secret"), none, "welcome"))
        assertContentEquals(hex("toPhoneKey"), Protocol.derive(hex("secret"), salt, "laptop to phone"))
        assertContentEquals(hex("toLaptopKey"), Protocol.derive(hex("secret"), salt, "phone to laptop"))
    }

    @Test fun setupPackets() {
        val body = Protocol.helloBody(hex("phoneNonce"), hex("phoneId"), field("phoneName"))
        assertContentEquals(hex("hello"), Protocol.sealSetup(Protocol.HELLO, hex("keyId"), hex("helloKey"), hex("helloNonce"), body))
        val welcome = Protocol.readWelcome(Protocol.openSetup(hex("welcome"), hex("welcomeKey"))!!)!!
        assertContentEquals(hex("laptopNonce"), welcome.laptopNonce)
        assertEquals(session, welcome.sessionId)
        assertEquals("LAPTOP-1", welcome.name)
        assertEquals(Protocol.BEACON, Protocol.setupType(hex("beacon")))
    }

    @Test fun sessionPackets() {
        val toPhone = PacketCipher(session, hex("toPhoneKey"))
        val toLaptop = PacketCipher(session, hex("toLaptopKey"))
        val audio = toPhone.open(hex("audio"))!!
        assertEquals(7, audio.counter)
        assertContentEquals(hex("pcm"), audio.body)
        assertEquals(0, toPhone.open(hex("silence"))!!.body.size)
        val ping = toLaptop.open(hex("ping"))!!
        assertContentEquals(hex("ping"), toLaptop.seal(Protocol.PING, 1, ping.body))
    }

    @Test fun changedPacketsAreRejected() {
        val toPhone = PacketCipher(session, hex("toPhoneKey"))
        for (i in hex("status").indices) assertNull(toPhone.open(hex("status").also { it[i] = (it[i].toInt() xor 1).toByte() }))
    }

    @Test fun pairingCodes() {
        val id = "AAAAAAAAAAAAAAAAAAAAAA"
        val key = "A".repeat(42) + "A"
        val good = PairingCode.parse("bluespeaker://pair?v=1&id=$id&k=$key&p=47801&a=192.168.1.5,10.0.0.2&n=Asha%27s%20laptop")
        val code = assertIs<PairingCode.Valid>(good).code
        assertEquals("Asha's laptop", code.name)
        assertEquals(listOf("192.168.1.5", "10.0.0.2"), code.addresses)
        assertIs<PairingCode.NewerVersion>(PairingCode.parse("bluespeaker://pair?v=2&x=1"))
        for (bad in listOf("", "https://example.com", "bluespeaker://pair?v=1", "bluespeaker://pair?v=1&id=$id&k=AAAA&p=1&a=",
            "bluespeaker://pair?v=1&id=$id&k=$key&p=99999&a=1.2.3.4")) assertIs<PairingCode.NotOurs>(PairingCode.parse(bad), bad)
        // Host names are dropped, so a code cannot make the phone look up an internet address.
        val named = PairingCode.parse("bluespeaker://pair?v=1&id=$id&k=$key&p=1&a=evil.example,10.0.0.2")
        assertEquals(listOf("10.0.0.2"), assertIs<PairingCode.Valid>(named).code.addresses)
    }
}
