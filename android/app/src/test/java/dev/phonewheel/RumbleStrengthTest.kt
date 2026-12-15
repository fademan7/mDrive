package dev.phonewheel

import org.junit.Assert.*
import org.junit.Test

class RumbleStrengthTest {
    @Test fun respectsLegacyMuteAndSavedSettings() {
        assertEquals(80, RumbleStrength.initial(null, true))
        assertEquals(0, RumbleStrength.initial(null, false))
        assertEquals(0, RumbleStrength.initial(0, true))
        assertEquals(54, RumbleStrength.initial(54, false))
        assertEquals(100, RumbleStrength.initial(300, true))
        assertEquals(0, RumbleStrength.initial(-5, true))
    }

    @Test fun tunedLevelsRetainBreaksAndHeadroom() {
        val defaults = (1..3).map { RumbleStrength.pulse(it, RumbleStrength.DEFAULT)!! }
        assertEquals(listOf(115, 191, 255), defaults.map { it.amplitude })
        assertEquals(listOf(24L, 44L, 74L), defaults.map { it.onMs })
        assertTrue(defaults[1].periodMs > 55)
        assertTrue(defaults[1].periodMs < 95)
        assertTrue(RumbleStrength.pulse(2, 100)!!.amplitude > defaults[1].amplitude)
        assertEquals(255, RumbleStrength.pulse(3, 100)!!.amplitude)
    }

    @Test fun muteAndIncreasingStrengthStayWithinLimits() {
        for (level in 1..3) {
            assertNull(RumbleStrength.pulse(level, 0))
            var previous = 0.0
            for (percent in 1..100) {
                val pulse = RumbleStrength.pulse(level, percent)!!
                assertTrue(pulse.amplitude in 1..255)
                assertTrue(pulse.onMs in 1..pulse.periodMs - 20)
                val average = pulse.amplitude * pulse.onMs.toDouble() / pulse.periodMs
                assertTrue(average >= previous)
                previous = average
            }
        }
    }
}
