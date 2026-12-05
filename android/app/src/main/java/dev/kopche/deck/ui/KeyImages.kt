package dev.kopche.deck.ui

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.util.LruCache
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import dev.kopche.deck.log.KLog
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.concurrent.TimeUnit

/**
 * Custom key pictures ("img:<sha256>", docs/protocol.md §5.1): fetched once from the PC (GET /img/<sha256>), kept on
 * disk by hash (a hash never changes its picture), and in memory while shown.
 */
object KeyImages {
    data class Source(val baseUrl: String, val authorization: String)

    private var dir: File? = null
    private var source: () -> Source? = { null }
    private val memory = LruCache<String, ImageBitmap>(64)
    private val http by lazy { OkHttpClient.Builder().connectTimeout(3, TimeUnit.SECONDS).readTimeout(5, TimeUnit.SECONDS).build() }

    fun init(context: Context, source: () -> Source?) {
        dir = File(context.cacheDir, "key-images").apply { mkdirs() }
        this.source = source
    }

    /** "img:<64 hex>" → the hash, else null. */
    fun hashOf(icon: String?): String? =
        icon?.takeIf { it.startsWith("img:") }?.substring(4)?.takeIf { h -> h.length == 64 && h.all { it.isDigit() || it in 'a'..'f' } }

    suspend fun load(hash: String): ImageBitmap? {
        memory.get(hash)?.let { return it }
        return withContext(Dispatchers.IO) {
            val file = dir?.let { File(it, hash) }
            val bytes = file?.takeIf { it.exists() }?.readBytes() ?: fetch(hash)?.also { b -> file?.writeBytes(b) }
            bytes?.let { BitmapFactory.decodeByteArray(it, 0, it.size) }?.asImageBitmap()?.also { memory.put(hash, it) }
        }
    }

    private fun fetch(hash: String): ByteArray? {
        val s = source() ?: return null
        return runCatching {
            http.newCall(Request.Builder().url("${s.baseUrl}/img/$hash").header("Authorization", s.authorization).build()).execute().use { r ->
                if (r.isSuccessful) r.body?.bytes() else { KLog.w("IMG", "hash" to hash.take(8), "http" to r.code); null }
            }
        }.onFailure { KLog.w("IMG", "hash" to hash.take(8), "error" to it.message) }.getOrNull()
    }

    /** A picture chosen on the phone, as PNG at most 256 px wide/high (JPEG if the PNG would be too big). */
    fun shrink(context: Context, uri: Uri): ByteArray? = runCatching {
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        context.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it, null, bounds) }
        var sample = 1
        while (bounds.outWidth / (sample * 2) >= 256 && bounds.outHeight / (sample * 2) >= 256) sample *= 2
        val raw = context.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it, null, BitmapFactory.Options().apply { inSampleSize = sample }) }
            ?: return null
        val scale = minOf(1f, 256f / maxOf(raw.width, raw.height))
        val bmp = if (scale < 1f) Bitmap.createScaledBitmap(raw, (raw.width * scale).toInt().coerceAtLeast(1), (raw.height * scale).toInt().coerceAtLeast(1), true) else raw
        val png = ByteArrayOutputStream().also { bmp.compress(Bitmap.CompressFormat.PNG, 100, it) }.toByteArray()
        if (png.size <= 400 * 1024) png else ByteArrayOutputStream().also { bmp.compress(Bitmap.CompressFormat.JPEG, 85, it) }.toByteArray()
    }.onFailure { KLog.w("IMG", "event" to "shrink-failed", "error" to it.message) }.getOrNull()
}

/** The picture for an "img:" icon, or null while loading / when it can't be loaded. */
@Composable
fun rememberKeyImage(icon: String?): ImageBitmap? {
    val hash = KeyImages.hashOf(icon) ?: return null
    val image by produceState<ImageBitmap?>(null, hash) { value = KeyImages.load(hash) }
    return image
}
