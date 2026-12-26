package io.github.vignesh150606.bluespeaker

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import io.github.vignesh150606.bluespeaker.engine.KNOCK_MS
import io.github.vignesh150606.bluespeaker.engine.LocalLink
import io.github.vignesh150606.bluespeaker.engine.Presence
import io.github.vignesh150606.bluespeaker.engine.SpeakerClient
import io.github.vignesh150606.bluespeaker.engine.Surroundings
import io.github.vignesh150606.bluespeaker.engine.presenceAfter
import java.io.IOException
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket

/**
 * Opens sockets that reach the laptop.
 *
 * When Wi-Fi has no internet, Android sends traffic over mobile data instead, where the
 * laptop does not exist. Tying the socket to the Wi-Fi network avoids that. When the phone
 * is itself the hotspot or USB modem there is no such network, and a plain socket works.
 */
class LocalNetwork(context: Context) : Surroundings {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private var attempts = 0

    @Suppress("DEPRECATION") // The replacement only reports changes, not the networks there now.
    private fun networks() = connectivity.allNetworks.toList()

    fun openSocket(targets: List<InetAddress>): DatagramSocket {
        val socket = SpeakerClient.openLocalSocket(targets)
        // If the laptop's address has changed nothing matches, so try both ways in turn.
        val chosen = networkWith(targets) ?: networks().firstOrNull(::isLocal).takeIf { attempts++ % 2 == 0 }
        chosen?.bindSocket(socket)
        return socket
    }

    private fun networkWith(targets: List<InetAddress>) = networks().filter(::isLocal).firstOrNull { network ->
        connectivity.getLinkProperties(network)?.linkAddresses.orEmpty().any { link ->
            targets.any { LocalLink(link.address, link.prefixLength).reaches(it) }
        }
    }

    private fun isLocal(network: Network): Boolean {
        val capabilities = connectivity.getNetworkCapabilities(network) ?: return false
        return !capabilities.hasTransport(NetworkCapabilities.TRANSPORT_VPN) &&
            (capabilities.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ||
                capabilities.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET))
    }

    /** Android does not list its own hotspot as a network, so ask the system below it. */
    override fun links(): List<LocalLink>? {
        val elsewhere = networks().filterNot(::isLocal).mapNotNull { connectivity.getLinkProperties(it)?.interfaceName }.toSet()
        return try {
            NetworkInterface.getNetworkInterfaces()?.toList()?.filter { it.name !in elsewhere && it.isUp && !it.isLoopback }
                ?.flatMap { it.interfaceAddresses.orEmpty() }
                // Mobile data and VPNs lead to one other end, so they have no broadcast address.
                ?.filter { it.address is Inet4Address && it.broadcast != null }
                ?.map { LocalLink(it.address, it.networkPrefixLength.toInt()) }
        } catch (_: IOException) {
            null
        }
    }

    override fun knock(target: InetAddress, port: Int): Presence = try {
        Socket().use {
            networkWith(listOf(target))?.bindSocket(it)
            it.connect(InetSocketAddress(target, port), KNOCK_MS)
        }
        Presence.PRESENT
    } catch (failure: IOException) {
        presenceAfter(failure)
    }
}
