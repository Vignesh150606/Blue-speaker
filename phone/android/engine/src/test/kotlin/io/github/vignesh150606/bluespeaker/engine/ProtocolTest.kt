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
        val good = field("pairingCode")
        val code = assertIs<PairingCode.Valid>(PairingCode.parse(good)).code
        assertContentEquals(hex("laptopId"), code.laptopId)
        assertContentEquals(hex("secret"), code.secret)
        assertEquals(listOf("192.168.1.5", "10.0.0.2"), code.addresses)
        assertEquals(47801, code.port)
        assertIs<PairingCode.NewerVersion>(PairingCode.parse("BSPK2:ANYTHING"))
        for (bad in listOf("", "https://example.com", "BSPK1:", "BSPK1:ABC", good.dropLast(1), good + "0", good.replace('0', 'a'), "BSPK1:" + ":".repeat(87))) {
            assertIs<PairingCode.NotOurs>(PairingCode.parse(bad), bad)
        }
    }
}
