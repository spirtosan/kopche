package dev.kopche.deck.store

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import dev.kopche.deck.net.AgentTarget
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** The PC this deck is paired with. The token is stored encrypted with an Android Keystore key. */
data class Pairing(
    val agentId: String,
    val agentName: String,
    val hosts: List<String>,
    val port: Int,
    val deviceId: String,
    val token: String,
) {
    fun target() = AgentTarget(agentId, agentName, hosts, port)
}

class PairingStore(context: Context) {
    private val prefs = context.getSharedPreferences("kopche_pairing", Context.MODE_PRIVATE)

    fun load(): Pairing? {
        val agentId = prefs.getString("agentId", null) ?: return null
        val token = prefs.getString("token", null)?.let { runCatching { decrypt(it) }.getOrNull() } ?: return null
        return Pairing(
            agentId = agentId,
            agentName = prefs.getString("agentName", null) ?: "PC",
            hosts = prefs.getString("hosts", null).orEmpty().split(',').filter { it.isNotBlank() },
            port = prefs.getInt("port", 48200),
            deviceId = prefs.getString("deviceId", null) ?: return null,
            token = token,
        )
    }

    fun save(p: Pairing) {
        prefs.edit()
            .putString("agentId", p.agentId)
            .putString("agentName", p.agentName)
            .putString("hosts", p.hosts.joinToString(","))
            .putInt("port", p.port)
            .putString("deviceId", p.deviceId)
            .putString("token", encrypt(p.token))
            .apply()
    }

    /** Remembers a Wi-Fi address that worked, so it is tried first next time (DHCP may change it). */
    fun rememberHost(host: String) {
        val p = load() ?: return
        if (host == "127.0.0.1" || p.hosts.firstOrNull() == host) return
        prefs.edit().putString("hosts", (listOf(host) + p.hosts.filter { it != host }).take(5).joinToString(",")).apply()
    }

    fun clear() = prefs.edit().clear().apply()

    // ---------- Keystore AES-GCM ----------

    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getEntry(ALIAS, null) as? KeyStore.SecretKeyEntry)?.let { return it.secretKey }
        val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        gen.init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build(),
        )
        return gen.generateKey()
    }

    private fun encrypt(plain: String): String {
        val c = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.ENCRYPT_MODE, key()) }
        val out = c.iv + c.doFinal(plain.toByteArray(Charsets.UTF_8))
        return Base64.encodeToString(out, Base64.NO_WRAP)
    }

    private fun decrypt(stored: String): String {
        val all = Base64.decode(stored, Base64.NO_WRAP)
        val c = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, all, 0, 12)) }
        return String(c.doFinal(all, 12, all.size - 12), Charsets.UTF_8)
    }

    private companion object {
        const val ALIAS = "kopche_token_key"
    }
}
