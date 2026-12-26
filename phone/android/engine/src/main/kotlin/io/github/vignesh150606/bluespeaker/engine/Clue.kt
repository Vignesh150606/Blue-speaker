package io.github.vignesh150606.bluespeaker.engine

import java.net.Inet4Address
import java.net.InetAddress
import java.net.SocketTimeoutException

/** Why the laptop is most likely not found. None of these is certain, so the screen must not say so. */
enum class Clue {
    /** This phone has no Wi-Fi, hotspot or cable. */
    NO_NETWORK,
    /** This phone is on another network than when the laptop was last seen. Common with hotspots, whose addresses change at each start. */
    OTHER_NETWORK,
    /** Something answers at the laptop's address, but not Blue Speaker. */
    APP_CLOSED,
    /** Nothing answers there. The laptop is off or elsewhere, or the network keeps devices apart. */
    NOT_HERE,
    /** The laptop announces itself, but what this phone sends does not get through. */
    BLOCKED,
}

/** What happened when knocking at an address. */
enum class Presence { PRESENT, ABSENT, UNKNOWN }

/** One of this phone's own addresses in a network where a laptop could be. */
class LocalLink(val address: InetAddress, private val prefixLength: Int) {
    fun reaches(target: InetAddress): Boolean {
        if (address !is Inet4Address || target !is Inet4Address) return false
        val a = address.address
        val b = target.address
        return (0 until prefixLength).all { bit ->
            val mask = 0x80 shr (bit % 8)
            (a[bit / 8].toInt() and mask) == (b[bit / 8].toInt() and mask)
        }
    }
}

/** What the phone can find out about the networks around it. */
interface Surroundings {
    /** Null if the system does not say. */
    fun links(): List<LocalLink>?

    /** Knocks at an address in one of the [links]. May take [KNOCK_MS]. */
    fun knock(target: InetAddress, port: Int): Presence
}

/** Longer than the three seconds after which Linux gives up on an address that nobody has. */
const val KNOCK_MS = 5000

/**
 * What a failed connection says. A computer that is there refuses, or its firewall says nothing at
 * all. If nobody has the address, the phone's own system says that there is no way to it.
 */
fun presenceAfter(failure: Exception): Presence {
    if (failure is SocketTimeoutException) return Presence.PRESENT
    val words = generateSequence<Throwable>(failure) { it.cause }.take(5).joinToString { "${it.javaClass.simpleName} ${it.message}" }
    return when {
        listOf("NoRouteToHost", "EHOSTUNREACH", "No route to host", "Host unreachable").any { it in words } -> Presence.ABSENT
        listOf("ECONNREFUSED", "refused").any { it in words } -> Presence.PRESENT
        else -> Presence.UNKNOWN
    }
}

/**
 * Puts the signs together.
 * @param heard whether the laptop's announcements arrive
 * @param listening whether they could: another app may hold the port they come to
 */
fun findClue(heard: Boolean, listening: Boolean, targets: List<InetAddress>, port: Int, around: Surroundings): Clue? {
    if (heard) return Clue.BLOCKED
    val links = around.links() ?: return null
    if (links.isEmpty()) return Clue.NO_NETWORK
    val near = targets.distinct().filter { target -> links.any { it.reaches(target) } }
    if (near.isEmpty()) return Clue.OTHER_NETWORK
    val found = near.map { around.knock(it, port) }
    return when {
        Presence.PRESENT in found -> if (listening) Clue.APP_CLOSED else null
        Presence.UNKNOWN in found -> null
        else -> Clue.NOT_HERE
    }
}
