package io.github.vignesh150606.bluespeaker

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import io.github.vignesh150606.bluespeaker.engine.Laptop
import org.json.JSONArray
import org.json.JSONObject
import java.security.GeneralSecurityException
import java.security.KeyStore
import java.security.SecureRandom
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * Remembers paired laptops. The file is encrypted with a key that Android's Keystore
 * never hands out, so copying the file off the phone reveals nothing.
 */
class LaptopStore private constructor(context: Context) {
    private val prefs = context.getSharedPreferences("laptops", Context.MODE_PRIVATE)
    private var data = load()

    val phoneId: ByteArray get() = decode(data.getString("phoneId"))

    @Synchronized
    fun all(): List<Laptop> {
        val list = data.getJSONArray("laptops")
        return (0 until list.length()).map { toLaptop(list.getJSONObject(it)) }
    }

    fun find(id: String) = all().firstOrNull { encode(it.id) == id }

    /** Adds a laptop, or replaces the one with the same id. The newest comes first. */
    @Synchronized
    fun save(laptop: Laptop) {
        replaceAll(listOf(laptop) + all().filterNot { it.id.contentEquals(laptop.id) })
    }

    @Synchronized
    fun remove(id: String) {
        replaceAll(all().filterNot { encode(it.id) == id })
    }

    private fun replaceAll(laptops: List<Laptop>) {
        data.put("laptops", JSONArray(laptops.map(::toJson)))
        write()
    }

    private fun toJson(laptop: Laptop) = JSONObject()
        .put("id", encode(laptop.id)).put("secret", encode(laptop.secret)).put("name", laptop.name)
        .put("addresses", JSONArray(laptop.addresses)).put("port", laptop.port)

    private fun toLaptop(json: JSONObject): Laptop {
        val addresses = json.getJSONArray("addresses")
        return Laptop(
            decode(json.getString("id")), decode(json.getString("secret")), json.getString("name"),
            (0 until addresses.length()).map(addresses::getString), json.getInt("port"),
        )
    }

    private fun load(): JSONObject {
        val saved = prefs.getString("data", null)
        if (saved != null) {
            try {
                val bytes = decode(saved)
                val cipher = Cipher.getInstance(CIPHER)
                cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, bytes, 0, 12))
                return JSONObject(String(cipher.doFinal(bytes, 12, bytes.size - 12)))
            } catch (_: GeneralSecurityException) {
                // The key is gone, for example after moving to a new phone. Start fresh and pair again.
            }
        }
        val fresh = JSONObject().put("phoneId", encode(ByteArray(16).also(SecureRandom()::nextBytes))).put("laptops", JSONArray())
        data = fresh
        write()
        return fresh
    }

    private fun write() {
        val cipher = Cipher.getInstance(CIPHER)
        cipher.init(Cipher.ENCRYPT_MODE, key())
        prefs.edit().putString("data", encode(cipher.iv + cipher.doFinal(data.toString().toByteArray()))).apply()
    }

    private fun key(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey(KEY_NAME, null) as? SecretKey)?.let { return it }
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        generator.init(
            KeyGenParameterSpec.Builder(KEY_NAME, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build(),
        )
        return generator.generateKey()
    }

    companion object {
        private const val KEY_NAME = "laptops"
        private const val CIPHER = "AES/GCM/NoPadding"
        private var instance: LaptopStore? = null

        /** One shared copy, so the screen and the service never overwrite each other's changes. */
        @Synchronized
        fun get(context: Context) = instance ?: LaptopStore(context.applicationContext).also { instance = it }

        fun encode(bytes: ByteArray): String = Base64.encodeToString(bytes, Base64.NO_WRAP)
        private fun decode(text: String): ByteArray = Base64.decode(text, Base64.NO_WRAP)
    }
}
