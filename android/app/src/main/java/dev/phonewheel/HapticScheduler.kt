package dev.phonewheel

import android.content.Context
import android.os.*

class HapticScheduler(context: Context) {
    private val vibrator = context.getSystemService(VibratorManager::class.java).defaultVibrator
    private val handler = Handler(Looper.getMainLooper())
    private val priority = mapOf(1 to 100, 2 to 90, 3 to 80, 4 to 60, 5 to 30, 6 to 10, 7 to 0)
    private val enabled = setOf(1, 2, 8)
    private val prefs = context.getSharedPreferences("phonewheel_settings", Context.MODE_PRIVATE)
    private val strengthKey = "vibrationStrength"
    var strength = RumbleStrength.initial(
        if (prefs.contains(strengthKey)) prefs.getInt(strengthKey, RumbleStrength.DEFAULT) else null,
        prefs.getBoolean("gameRumble", true))
        private set
    val gameRumbleEnabled get() = strength > 0

    fun setVibrationStrength(value: Int) {
        val next = value.coerceIn(0, 100)
        if (strength == next) return
        strength = next
        // Stop an old pattern immediately. Only fresh packets may restart it.
        cancel()
    }

    fun saveStrength(preview: Boolean) {
        prefs.edit().putInt(strengthKey, strength).putBoolean("gameRumble", gameRumbleEnabled).apply()
        if (preview && event == 0) {
            val pulse = RumbleStrength.pulse(2, strength) ?: return
            vibrator.vibrate(VibrationEffect.createOneShot(pulse.onMs, pulse.amplitude))
        }
    }
    private var event = 0
    private var generation = 0
    private var currentLevel = 0
    var gameFramesPlayed = 0L; private set
    var observedGameLevels = 0; private set

    fun offer(frame: HapticFrame) {
        if (frame.event == 0) { cancel(); return }
        if (!gameRumbleEnabled) return
        if (frame.event !in enabled || (event != 0 && (priority[frame.event] ?: 0) < (priority[event] ?: 0))) return
        if (frame.event == 8) { gameFramesPlayed++; observedGameLevels = observedGameLevels or (1 shl frame.level) }
        val same = frame.event == event
        event = frame.event; val mine = ++generation
        handler.postDelayed({ if (generation == mine) cancel() }, frame.leaseMs.toLong())
        if (!same || currentLevel != frame.level) { currentLevel = frame.level; play(frame.event, frame.level) }
    }

    private fun play(type: Int, level: Int) {
        val pulse = RumbleStrength.pulse(level, strength) ?: return
        val effect = if (type == 8) {
            // Duty cycle remains distinguishable on devices that quantize or
            // ignore amplitude. Renewals extend the lease without restarting.
            VibrationEffect.createWaveform(longArrayOf(0, pulse.onMs, pulse.periodMs - pulse.onMs),
                intArrayOf(0, pulse.amplitude, 0), 0)
        } else if (type == 1)
            VibrationEffect.createWaveform(longArrayOf(0, 20, 60, 20), intArrayOf(0, pulse.amplitude, 0, pulse.amplitude), -1)
        else VibrationEffect.createOneShot(60, pulse.amplitude)
        vibrator.vibrate(effect)
    }
    fun cancel() { generation++; event = 0; currentLevel = 0; vibrator.cancel() }

    fun test(): Boolean {
        cancel()
        if (!vibrator.hasVibrator()) return false
        vibrator.vibrate(VibrationEffect.createOneShot(250, VibrationEffect.DEFAULT_AMPLITUDE))
        return true
    }
}
