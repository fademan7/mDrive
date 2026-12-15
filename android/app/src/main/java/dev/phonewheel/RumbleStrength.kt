package dev.phonewheel

import kotlin.math.roundToInt
import kotlin.math.roundToLong

/** The slider controls both Xbox and Wheel. 80% uses the tuned profile. */
internal object RumbleStrength {
    const val DEFAULT = 80

    fun initial(saved: Int?, previouslyEnabled: Boolean): Int =
        (saved ?: if (previouslyEnabled) DEFAULT else 0).coerceIn(0, 100)

    data class Pulse(val amplitude: Int, val onMs: Long, val periodMs: Long)

    fun pulse(level: Int, strength: Int): Pulse? {
        val percent = strength.coerceIn(0, 100)
        if (percent == 0) return null
        val base = when (level) {
            1 -> Pulse(115, 24, 80) // Launch
            2 -> Pulse(191, 44, 80) // One shift, repeated on sustained kerbs
            3 -> Pulse(255, 74, 100) // Leave a gap even under sustained slip
            else -> return null
        }
        // Devices without amplitude control still respond to pulse length.
        val gain = percent.toDouble() / DEFAULT
        return Pulse((base.amplitude * gain).roundToInt().coerceIn(1, 255),
            (base.onMs * gain).roundToLong().coerceIn(4L, base.periodMs - 20L), base.periodMs)
    }
}
