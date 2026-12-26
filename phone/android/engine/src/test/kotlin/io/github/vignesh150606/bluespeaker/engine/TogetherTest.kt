package io.github.vignesh150606.bluespeaker.engine

import kotlin.math.*
import kotlin.random.Random
import kotlin.test.*

/** Two phones that play as one. Times are in microseconds by the laptop's clock unless they say otherwise. */
class TogetherTest {
    /** Noise without its highest notes. Those would stop matching at a hundredth of the shift an ear can notice. */
    private val source = FloatArray(48000 * 80).also { out ->
        val random = Random(3)
        var slow = 0f
        var slower = 0f
        for (i in out.indices) {
            slow += ((random.nextFloat() - 0.5f) * 200_000 - slow) * 0.06f
            slower += (slow - slower) * 0.06f
            out[i] = slower
        }
    }

    private fun packet(counter: Long) = ShortArray(Protocol.SAMPLES_PER_PACKET) { source[(counter * 240 + it / 2).toInt()].toInt().toShort() }

    private class Event(val at: Long, val act: () -> Unit)

    /** A phone whose clock is [ahead] and whose sound chip runs [ppm] millionths fast, [outputUs] from sound to ear. */
    private inner class Phone(val ahead: Long, val ppm: Double, val outputUs: Long, val seed: Int, val loss: Double = 0.0, mode: Mode = Mode.VIDEO) {
        val playout = Playout(mode)
        val clock = SharedClock()
        val random = Random(seed)
        private val events = java.util.PriorityQueue<Event>(compareBy { it.at })
        private var reads = 0L

        /** What was heard and when: the time of the first sample of each chunk, and the chunk. */
        val heard = ArrayList<Pair<Long, ShortArray>>()

        fun later(at: Long, act: () -> Unit) { events += Event(at, act) }
        fun wifi() = 1500L + (random.nextDouble().pow(4) * 25_000).toLong() // mostly quick, sometimes 25 ms

        fun send(counter: Long, at: Long) {
            val lost = random.nextDouble() < loss
            later(at + wifi() + if (lost) 30_000 else 0) { playout.put(counter, packet(counter)) } // lost ones are asked for again
        }

        /** PING and STATUS, four times a second. */
        fun talk(at: Long, due: () -> Long) = later(at) {
            val arrived = at + wifi()
            val answered = arrived + 200
            val received = answered + wifi()
            later(received) {
                clock.add(at + ahead, received + ahead, answered, 200)
                playout.due = due() - clock.offset!!.toLong()
            }
        }

        /** Runs until [until]. Android's report of when sound is heard wobbles by up to 0.3 ms. */
        fun run(until: Long) {
            while (true) {
                val at = (reads * 5000 / (1 + ppm / 1e6)).toLong()
                if (at > until) return
                while (events.isNotEmpty() && events.peek().at <= at) events.poll().act()
                val chunk = ShortArray(Protocol.SAMPLES_PER_PACKET)
                val wobble = random.nextInt(-300, 300)
                playout.read(chunk, at + ahead, at + outputUs + ahead + wobble)
                heard += (at + outputUs) to chunk
                reads++
            }
        }

        /** The sound around [time], 100 ms of it, at exactly 48 kHz by the laptop's clock. */
        fun around(time: Long): DoubleArray {
            val rate = 48000 * (1 + ppm / 1e6) / 1e6
            val first = heard[0].first
            return DoubleArray(4800) {
                val at = (time - first + it * 1e6 / 48000) * rate
                val i = at.toInt()
                fun sample(n: Int) = heard[n / 240].second[n % 240 * 2].toDouble()
                sample(i) + (sample(i + 1) - sample(i)) * (at - i)
            }
        }
    }

    /** How many microseconds [b] is behind [a] around [time], found by sliding one over the other. */
    private fun behind(a: Phone, b: Phone, time: Long): Double {
        val x = a.around(time)
        fun match(shift: Double): Double {
            val y = b.around(time + shift.toLong())
            return x.indices.sumOf { x[it] * y[it] } / sqrt(x.sumOf { it * it } * y.sumOf { it * it } + 1)
        }
        val rough = (-1500..1500).maxBy { match(it * 20.0) } * 20.0
        assertTrue(match(rough) > 0.5, "the two phones play different sound at ${time / 1_000_000.0} s: ${match(rough)}")
        return rough
    }

    @Test fun twoPhonesStayInStep() {
        // Far apart in every way: clocks a day off, chips 120 millionths apart, 90 ms apart in delay.
        val a = Phone(ahead = 86_400_000_000, ppm = 60.0, outputUs = 35_000, seed = 1)
        val b = Phone(ahead = -5_000_000, ppm = -60.0, outputUs = 125_000, seed = 2, loss = 0.02)
        val needed = 60_000L + 125_000 + 20_000
        // Sound stops for good five seconds after 20 s, and comes back without the packets knowing why.
        var shift = 0L
        val start = 400_000L
        val seconds = 60
        for (c in 0 until seconds * 200L) {
            val pause = if (c >= 4000) 5_000_000L else 0
            // The laptop hands over sound in pairs, every 10 ms.
            val sent = start + pause + c / 2 * 10_000
            a.send(c, sent)
            b.send(c, sent)
        }
        for (phone in listOf(a, b)) {
            phone.later(start + 20_000_000 + 20_000) { phone.playout.status(4000, true) }
            for (t in 0..9L) phone.talk(t * 50_000) { start + needed + shift }
            for (t in 2..(seconds + 5) * 4L) phone.talk(t * 250_000) { start + needed + shift }
        }
        a.run(24_900_000); b.run(24_900_000)
        shift = 5_000_000 // the laptop counts anew after a pause
        a.run(62_000_000); b.run(62_000_000)

        val times = (2..19).map { it * 1_000_000L } + (27..60).map { it * 1_000_000L }
        val apart = times.associateWith { abs(behind(a, b, it)) }
        val worst = apart.maxBy { it.value }
        println("apart, by second: " + apart.entries.joinToString { "${it.key / 1_000_000}: ${it.value.toInt()}" })
        println("apart: worst ${worst.value} us at ${worst.key / 1e6} s, average ${apart.values.average().toInt()} us")
        assertTrue(worst.value < 2000, "apart by ${worst.value} us at ${worst.key / 1e6} s")
        assertEquals(0, a.playout.interruptions + b.playout.interruptions)
    }

    @Test fun aRoomOfPhonesStaysInStep() {
        val phones = listOf(
            Phone(ahead = 0, ppm = 40.0, outputUs = 35_000, seed = 1),
            Phone(ahead = 9_000_000_000, ppm = -55.0, outputUs = 125_000, seed = 2, loss = 0.02),
            Phone(ahead = -70_000_000, ppm = 10.0, outputUs = 60_000, seed = 3, loss = 0.01),
            Phone(ahead = 5_000, ppm = 60.0, outputUs = 90_000, seed = 4, mode = Mode.MUSIC),
        )
        for (phone in phones) {
            for (c in 0 until 4000L) phone.send(c, 400_000 + c / 2 * 10_000)
            for (t in 0..80L) phone.talk(t * 250_000) { 400_000L + 60_000 + 125_000 + 220_000 }
            phone.run(20_000_000)
        }
        val worst = phones.drop(1).maxOf { phone -> (3..18).maxOf { abs(behind(phones[0], phone, it * 1_000_000L)) } }
        println("apart: room, worst $worst us")
        assertTrue(worst < 2000, "apart by $worst us")
        assertEquals(0, phones.sumOf { it.playout.interruptions })
    }

    @Test fun nudgeMovesOnePhone() {
        val a = Phone(0, 0.0, 50_000, 1)
        val b = Phone(0, 0.0, 50_000, 2).apply { playout.earlierMs = 12 }
        for (c in 0 until 2000L) { a.send(c, c * 5000); b.send(c, c * 5000) }
        for (phone in listOf(a, b)) {
            for (t in 0..40L) phone.talk(t * 250_000) { 200_000 }
            phone.run(9_000_000)
        }
        assertEquals(-12_000.0, behind(a, b, 6_000_000), 700.0)
    }

    @Test fun goingBackToOnePhoneKeepsPlaying() {
        val a = Phone(0, 0.0, 50_000, 1)
        for (c in 0 until 2400L) a.send(c, c * 5000)
        for (t in 0..20L) a.talk(t * 250_000) { 300_000 }
        a.later(6_000_000) { a.playout.due = null }
        a.run(11_000_000)
        assertTrue(a.playout.bufferedMs in 45..80, "buffered ${a.playout.bufferedMs}")
        assertEquals(0, a.playout.interruptions)
    }

    @Test fun clockSurvivesSlowAnswers() {
        val random = Random(5)
        val clock = SharedClock()
        for (i in 0 until 200) {
            val sent = i * 250_000L
            // Every way there is quick, but two in three ways back are held up by 5 to 60 ms.
            val arrived = sent + 1000 + 777_000
            val back = if (random.nextInt(3) == 0) 1200L else random.nextLong(5000, 60_000)
            clock.add(sent, sent + 1000 + 300 + back, arrived + 300, 300)
            if (i > 30) assertEquals(777_000.0, clock.offset!!, 1000.0, "after $i")
        }
    }
}
