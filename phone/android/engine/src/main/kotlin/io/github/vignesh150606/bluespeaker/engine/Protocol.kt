package io.github.vignesh150606.bluespeaker.engine

import java.nio.ByteBuffer
import java.security.GeneralSecurityException
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/** The packet formats and keys from docs/protocol.md. */
object Protocol {
    const val VERSION = 1
    const val BEACON_PORT = 47800

    const val SAMPLE_RATE = 48000
    const val CHANNELS = 2
    const val FRAMES_PER_PACKET = 240
    const val SAMPLES_PER_PACKET = FRAMES_PER_PACKET * CHANNELS
    const val MS_PER_PACKET = 5

    const val SETUP_HEADER = 6
    const val KEY_ID = 8
    const val NONCE = 12
    const val SESSION_HEADER = 13

    const val BEACON = 1
    const val HELLO = 2
    const val WELCOME = 3
    const val UNKNOWN_KEY = 4
    const val WRONG_VERSION = 5
    const val AUDIO = 0x10
    const val STATUS = 0x11
    const val BYE = 0x12
    const val SONG_PIECE = 0x13
    const val PING = 0x20
    const val RESEND = 0x21
    const val PHONE_BYE = 0x22
    const val WANT_SONG = 0x23

    private val MAGIC = "BSPK".toByteArray()

    /** HKDF-SHA256. */
    fun derive(secret: ByteArray, salt: ByteArray, info: String, length: Int = 32): ByteArray {
        require(length <= 32)
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(if (salt.isEmpty()) ByteArray(32) else salt, "HmacSHA256"))
        val extracted = mac.doFinal(secret)
        mac.init(SecretKeySpec(extracted, "HmacSHA256"))
        mac.update("blue-speaker v1 $info".toByteArray())
        return mac.doFinal(byteArrayOf(1)).copyOf(length)
    }

    fun keyId(secret: ByteArray) = derive(secret, ByteArray(0), "key id", KEY_ID)

    fun setupPacket(type: Int, rest: ByteArray) = MAGIC + byteArrayOf(VERSION.toByte(), type.toByte()) + rest

    /** The packet type, or 0 if this is not a setup packet. */
    fun setupType(packet: ByteArray): Int =
        if (packet.size >= SETUP_HEADER && MAGIC.indices.all { packet[it] == MAGIC[it] }) packet[5].toInt() else 0

    fun sealSetup(type: Int, keyId: ByteArray, key: ByteArray, nonce: ByteArray, body: ByteArray): ByteArray {
        val head = setupPacket(type, keyId)
        return head + nonce + gcm(Cipher.ENCRYPT_MODE, key, nonce, head, body)
    }

    /** Null if the packet was not made with this key. */
    fun openSetup(packet: ByteArray, key: ByteArray): ByteArray? {
        val head = SETUP_HEADER + KEY_ID
        if (packet.size < head + NONCE + 16) return null
        return try {
            gcm(
                Cipher.DECRYPT_MODE, key, packet.copyOfRange(head, head + NONCE),
                packet.copyOf(head), packet.copyOfRange(head + NONCE, packet.size),
            )
        } catch (_: GeneralSecurityException) {
            null
        }
    }

    private fun gcm(mode: Int, key: ByteArray, nonce: ByteArray, aad: ByteArray, data: ByteArray): ByteArray {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(mode, SecretKeySpec(key, "AES"), GCMParameterSpec(128, nonce))
        cipher.updateAAD(aad)
        return cipher.doFinal(data)
    }

    fun helloBody(phoneNonce: ByteArray, phoneId: ByteArray, name: String): ByteArray {
        var shortened = name
        while (shortened.toByteArray().size > 64) shortened = shortened.dropLast(1)
        val text = shortened.toByteArray()
        return phoneNonce + phoneId + byteArrayOf(text.size.toByte()) + text
    }

    class Welcome(val phoneNonce: ByteArray, val laptopNonce: ByteArray, val sessionId: Int, val name: String)

    fun readWelcome(body: ByteArray): Welcome? {
        if (body.size < 37) return null
        val length = body[36].toInt() and 0xff
        if (body.size < 37 + length) return null
        val name = String(body, 37, length).filterNot { it.isISOControl() }.trim()
        return Welcome(body.copyOf(16), body.copyOfRange(16, 32), ByteBuffer.wrap(body, 32, 4).int, name.ifEmpty { "Laptop" })
    }
}

/** Encrypts or decrypts session packets in one direction. Not thread-safe. */
class PacketCipher(private val sessionId: Int, key: ByteArray) {
    private val cipher = Cipher.getInstance("AES/GCM/NoPadding")
    private val key = SecretKeySpec(key, "AES")

    class Opened(val type: Int, val counter: Long, val body: ByteArray)

    fun seal(type: Int, counter: Long, body: ByteArray): ByteArray {
        val head = ByteBuffer.allocate(Protocol.SESSION_HEADER).put(type.toByte()).putInt(sessionId).putLong(counter).array()
        cipher.init(Cipher.ENCRYPT_MODE, key, nonce(type, counter))
        cipher.updateAAD(head)
        return head + cipher.doFinal(body)
    }

    /** Null if the packet belongs to another session or was not made with this key. */
    fun open(packet: ByteArray): Opened? {
        if (packet.size < Protocol.SESSION_HEADER + 16) return null
        val head = ByteBuffer.wrap(packet)
        val type = head.get().toInt() and 0xff
        if (head.int != sessionId) return null
        val counter = head.long
        return try {
            cipher.init(Cipher.DECRYPT_MODE, key, nonce(type, counter))
            cipher.updateAAD(packet, 0, Protocol.SESSION_HEADER)
            Opened(type, counter, cipher.doFinal(packet, Protocol.SESSION_HEADER, packet.size - Protocol.SESSION_HEADER))
        } catch (_: GeneralSecurityException) {
            null
        }
    }

    private fun nonce(type: Int, counter: Long) =
        GCMParameterSpec(128, ByteBuffer.allocate(Protocol.NONCE).put(type.toByte()).put(ByteArray(3)).putLong(counter).array())
}

/** What a laptop's QR code says. The laptop's name comes later, once connected. */
class PairingCode(val laptopId: ByteArray, val secret: ByteArray, val addresses: List<String>, val port: Int) {
    sealed interface Result
    class Valid(val code: PairingCode) : Result
    data object NotOurs : Result
    data object NewerVersion : Result

    companion object {
        private const val ALPHABET = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ \$%*+-./:"

        fun parse(text: String): Result {
            val version = Regex("BSPK(\\d+):").matchAt(text, 0) ?: return NotOurs
            if (version.groupValues[1] != Protocol.VERSION.toString()) return NewerVersion
            val data = base45(text.substring(version.value.length)) ?: return NotOurs
            if (data.size < 50 || (data.size - 50) % 4 != 0) return NotOurs
            val port = ByteBuffer.wrap(data, 48, 2).short.toInt() and 0xffff
            val addresses = (50 until data.size step 4).map { at ->
                (at until at + 4).joinToString(".") { (data[it].toInt() and 0xff).toString() }
            }
            if (port == 0) return NotOurs
            return Valid(PairingCode(data.copyOf(16), data.copyOfRange(16, 48), addresses, port))
        }

        /** RFC 9285. Null if [text] is not valid. */
        private fun base45(text: String): ByteArray? {
            val out = ByteBuffer.allocate(text.length)
            for (part in text.chunked(3)) {
                var value = 0
                for (char in part.reversed()) {
                    val digit = ALPHABET.indexOf(char)
                    if (digit < 0) return null
                    value = value * 45 + digit
                }
                when {
                    part.length == 3 && value <= 0xffff -> out.putShort(value.toShort())
                    part.length == 2 && value <= 0xff -> out.put(value.toByte())
                    else -> return null
                }
            }
            return out.array().copyOf(out.position())
        }
    }
}
