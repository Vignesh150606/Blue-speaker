package io.github.vignesh150606.bluespeaker

import android.content.Context
import android.net.ConnectivityManager
import android.net.LinkAddress
import android.net.Network
import android.net.NetworkCapabilities
import io.github.vignesh150606.bluespeaker.engine.SpeakerClient
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress

/**
 * Opens sockets that reach the laptop.
 *
 * When Wi-Fi has no internet, Android sends traffic over mobile data instead, where the
 * laptop does not exist. Tying the socket to the Wi-Fi network avoids that. When the phone
 * is itself the hotspot or USB modem there is no such network, and a plain socket works.
 */
class LocalNetwork(context: Context) {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private var attempts = 0

    fun openSocket(targets: List<InetAddress>): DatagramSocket {
        val socket = SpeakerClient.openLocalSocket(targets)
        @Suppress("DEPRECATION") // The replacement only reports changes, not the networks there now.
        val networks = connectivity.allNetworks.filter(::isLocal)
        val matching = networks.firstOrNull { network ->
            val links = connectivity.getLinkProperties(network)?.linkAddresses.orEmpty()
            links.any { link -> targets.any { contains(link, it) } }
        }
        // If the laptop's address has changed nothing matches, so try both ways in turn.
        val chosen = matching ?: networks.firstOrNull().takeIf { attempts++ % 2 == 0 }
        chosen?.bindSocket(socket)
        return socket
    }

    private fun isLocal(network: Network): Boolean {
        val capabilities = connectivity.getNetworkCapabilities(network) ?: return false
        return !capabilities.hasTransport(NetworkCapabilities.TRANSPORT_VPN) &&
            (capabilities.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ||
                capabilities.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET))
    }

    private fun contains(link: LinkAddress, target: InetAddress): Boolean {
        if (link.address !is Inet4Address || target !is Inet4Address) return false
        val a = link.address.address
        val b = target.address
        return (0 until link.prefixLength).all { bit ->
            val mask = 0x80 shr (bit % 8)
            (a[bit / 8].toInt() and mask) == (b[bit / 8].toInt() and mask)
        }
    }
}
