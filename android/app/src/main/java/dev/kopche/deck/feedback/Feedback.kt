package dev.kopche.deck.feedback

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioManager
import android.media.SoundPool
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import dev.kopche.deck.R
import dev.kopche.deck.log.KLog

/** Feedback events (docs/ux.md §5–6). */
/** TAB (M28): a soft tick when a swipe opens another tab (no sound). */
enum class Fx { PRESS, LONG_PRESS, TOGGLE_ON, TOGGLE_OFF, ERROR, DONE, BUSY, TAB }

enum class Strength { LOW, MEDIUM, HIGH }

data class FeedbackSettings(
    val haptics: Boolean = true,
    val strength: Strength = Strength.HIGH,
    val sounds: Boolean = true,
    val soundVolume: Float = 0.6f,
    /** Off by default: a deck is a button box, people expect it to click even when the phone is on vibrate. */
    val silentInSilentMode: Boolean = false,
)

/**
 * Haptics + sounds.
 *
 * Haptics drive the vibrator directly (predefined effects on API 29+, waveforms below). View-based
 * performHapticFeedback is not used: HyperOS/MIUI silently drops some of those constants for apps.
 *
 * Sounds play on the media/game stream, not the system stream: Android mutes the system stream in
 * vibrate/silent mode, which would make the deck mute without the user choosing that.
 */
class Feedback(context: Context) {
    @Volatile var settings = FeedbackSettings()

    private val audio = context.getSystemService(AudioManager::class.java)
    private val vibrator: Vibrator? =
        if (Build.VERSION.SDK_INT >= 31) context.getSystemService(VibratorManager::class.java)?.defaultVibrator
        else @Suppress("DEPRECATION") context.getSystemService(Vibrator::class.java)

    private val pool = SoundPool.Builder()
        .setMaxStreams(4)
        .setAudioAttributes(
            AudioAttributes.Builder()
                .setUsage(AudioAttributes.USAGE_GAME)
                .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                .build(),
        )
        .build()

    private val sounds = mapOf(
        Fx.PRESS to pool.load(context, R.raw.click, 1),
        Fx.TOGGLE_ON to pool.load(context, R.raw.toggle_on, 1),
        Fx.TOGGLE_OFF to pool.load(context, R.raw.toggle_off, 1),
        Fx.ERROR to pool.load(context, R.raw.error, 1),
        Fx.BUSY to pool.load(context, R.raw.error, 1),
        Fx.DONE to pool.load(context, R.raw.done, 1),
    )

    fun play(fx: Fx) {
        val s = settings
        val vibrated = if (s.haptics) haptic(fx) else "off"
        val sound = if (s.sounds && fx != Fx.DONE && fx != Fx.LONG_PRESS && fx != Fx.TAB) sound(fx, s) else "off"
        KLog.d("FX", "fx" to fx, "haptic" to vibrated, "sound" to sound)
    }

    private fun sound(fx: Fx, s: FeedbackSettings): String {
        if (s.silentInSilentMode && audio?.ringerMode != AudioManager.RINGER_MODE_NORMAL) return "skipped-silent-mode"
        val id = sounds[fx] ?: return "none"
        return if (pool.play(id, s.soundVolume, s.soundVolume, 1, 0, 1f) != 0) "played" else "failed"
    }

    private fun haptic(fx: Fx): String {
        val v = vibrator ?: return "no-vibrator"
        if (!v.hasVibrator()) return "no-vibrator"
        v.vibrate(effect(fx))
        return "played"
    }

    private fun effect(fx: Fx): VibrationEffect {
        if (Build.VERSION.SDK_INT >= 29) {
            when (fx) {
                Fx.PRESS -> return VibrationEffect.createPredefined(
                    when (settings.strength) {
                        Strength.LOW -> VibrationEffect.EFFECT_TICK
                        Strength.MEDIUM -> VibrationEffect.EFFECT_CLICK
                        Strength.HIGH -> VibrationEffect.EFFECT_HEAVY_CLICK
                    },
                )
                Fx.LONG_PRESS -> return VibrationEffect.createPredefined(VibrationEffect.EFFECT_HEAVY_CLICK)
                Fx.TOGGLE_OFF -> return VibrationEffect.createPredefined(
                    if (settings.strength == Strength.LOW) VibrationEffect.EFFECT_TICK else VibrationEffect.EFFECT_CLICK,
                )
                Fx.ERROR -> return VibrationEffect.createPredefined(VibrationEffect.EFFECT_DOUBLE_CLICK)
                Fx.TAB -> return VibrationEffect.createPredefined(VibrationEffect.EFFECT_TICK)
                else -> Unit
            }
        }
        return when (fx) {
            Fx.PRESS -> VibrationEffect.createOneShot(15, when (settings.strength) { Strength.LOW -> 90; Strength.MEDIUM -> 170; Strength.HIGH -> 255 })
            Fx.LONG_PRESS -> VibrationEffect.createOneShot(30, 230)
            Fx.TOGGLE_ON -> VibrationEffect.createWaveform(longArrayOf(0, 18, 60, 28), intArrayOf(0, 200, 0, 255), -1)
            Fx.TOGGLE_OFF -> VibrationEffect.createOneShot(12, 110)
            Fx.ERROR -> VibrationEffect.createWaveform(longArrayOf(0, 40, 60, 40), intArrayOf(0, 255, 0, 255), -1)
            Fx.DONE -> VibrationEffect.createOneShot(120, 160)
            Fx.BUSY -> VibrationEffect.createOneShot(40, 80)
            Fx.TAB -> VibrationEffect.createOneShot(10, 120)
        }
    }

    fun release() = pool.release()
}
