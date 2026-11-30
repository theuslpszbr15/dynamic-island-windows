package io.github.theuslpszbr15.dynamicisland

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** The pairing (with its secret token), encrypted with a key that never leaves the Android Keystore. Every PC paired
 * before stays in a list (encrypted the same way), so the app can switch back without scanning again. */
object PairingStore {
    private const val PREFS = "link"
    private const val ENTRY = "pairing"
    private const val SAVED = "saved"
    private const val KEY_ALIAS = "dynamic-island-pairing"
    const val MAX_SAVED = 8

    fun load(context: Context): Pairing? =
        open(context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(ENTRY, null))?.let(Pairing::fromJson)

    fun save(context: Context, pairing: Pairing) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(ENTRY, seal(pairing.toJson())).apply()
        writeSaved(context, listOf(pairing) + saved(context).filterNot { it.fingerprint == pairing.fingerprint })
    }

    /** Every PC paired on this phone, the newest first (the current one included). */
    fun saved(context: Context): List<Pairing> {
        val json = open(context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(SAVED, null)) ?: return emptyList()
        return try {
            val list = org.json.JSONArray(json)
            (0 until list.length()).mapNotNull { Pairing.fromJson(list.optString(it)) }
        } catch (_: Exception) { emptyList() }
    }

    /** Takes a PC off the list (and unpairs it when it is the current one). */
    fun forget(context: Context, fingerprint: String) {
        writeSaved(context, saved(context).filterNot { it.fingerprint == fingerprint })
        if (load(context)?.fingerprint == fingerprint) clear(context)
    }

    private fun writeSaved(context: Context, list: List<Pairing>) {
        val json = org.json.JSONArray(list.take(MAX_SAVED).map { it.toJson() }).toString()
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(SAVED, seal(json)).apply()
    }

    private fun open(stored: String?): String? {
        stored ?: return null
        return try {
            val bytes = Base64.decode(stored, Base64.NO_WRAP)
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, bytes, 0, 12))
            String(cipher.doFinal(bytes, 12, bytes.size - 12), Charsets.UTF_8)
        } catch (e: Exception) {
            null
        }
    }

    private fun seal(text: String): String {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, key())
        return Base64.encodeToString(cipher.iv + cipher.doFinal(text.toByteArray(Charsets.UTF_8)), Base64.NO_WRAP)
    }

    fun clear(context: Context) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().remove(ENTRY).remove(PAUSED).apply()
    }

    private const val PAUSED = "paused"

    fun isPaused(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean(PAUSED, false)

    fun setPaused(context: Context, paused: Boolean) =
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean(PAUSED, paused).apply()

    private fun key(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey(KEY_ALIAS, null) as? SecretKey)?.let { return it }
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        generator.init(
            KeyGenParameterSpec.Builder(KEY_ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .build()
        )
        return generator.generateKey()
    }
}
