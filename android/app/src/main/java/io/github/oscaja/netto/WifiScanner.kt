// Lee las redes wifi que ve Android. Solo consulta: no cambia la conexión.
package io.github.oscaja.netto

import android.Manifest
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.location.LocationManager
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.wifi.ScanResult
import android.net.wifi.SupplicantState
import android.net.wifi.WifiManager
import android.os.Build
import android.os.SystemClock

class Link(val name: String, val bssid: String, val dbm: Int, val frequency: Int, val down: Int, val up: Int, val standard: Int, val address: String, val router: String, val dns: String)

class WifiScanner(private val c: Context) {
    private val wifi = c.getSystemService(WifiManager::class.java)
    private var receiver: BroadcastReceiver? = null

    fun permitted() = c.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED
    @Suppress("DEPRECATION") // la función nueva solo existe desde Android 9
    fun locationOn() = c.getSystemService(LocationManager::class.java).let {
        if (Build.VERSION.SDK_INT >= 28) it.isLocationEnabled else it.isProviderEnabled(LocationManager.GPS_PROVIDER) || it.isProviderEnabled(LocationManager.NETWORK_PROVIDER)
    }
    fun wifiOn() = wifi.isWifiEnabled
    fun ready() = permitted() && locationOn() && wifiOn()

    /** done recibe true si las redes son nuevas, o false si Android ha dejado las de antes. */
    fun listen(done: (Boolean) -> Unit) {
        stop()
        receiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) = done(intent.getBooleanExtra(WifiManager.EXTRA_RESULTS_UPDATED, false))
        }
        val filter = IntentFilter(WifiManager.SCAN_RESULTS_AVAILABLE_ACTION)
        if (Build.VERSION.SDK_INT >= 33) c.registerReceiver(receiver, filter, Context.RECEIVER_NOT_EXPORTED) else c.registerReceiver(receiver, filter)
    }

    fun stop() { receiver?.let(c::unregisterReceiver); receiver = null }

    /** false si Android rechaza el escaneo: solo deja pedir cuatro cada dos minutos. */
    @Suppress("DEPRECATION") // no hay otra forma de pedirlo
    fun scan() = try { wifi.startScan() } catch (_: SecurityException) { false }

    /** Lo último que ha visto Android. Se descarta lo que ya no aparecía en el escaneo más reciente. */
    fun nets(): List<WifiNet> {
        val all = try { wifi.scanResults.orEmpty() } catch (_: SecurityException) { return emptyList() }
        val newest = all.maxOfOrNull { it.timestamp } ?: return emptyList()
        return all.filter { newest - it.timestamp < 15_000_000 }.map(::net).filter { it.band != null }.sortedByDescending { it.dbm }
    }

    @Suppress("DEPRECATION") // SSID sigue siendo la única forma antes de Android 13
    private fun net(r: ScanResult): WifiNet {
        val width = when (r.channelWidth) { ScanResult.CHANNEL_WIDTH_40MHZ -> 40; ScanResult.CHANNEL_WIDTH_80MHZ, ScanResult.CHANNEL_WIDTH_80MHZ_PLUS_MHZ -> 80; ScanResult.CHANNEL_WIDTH_160MHZ -> 160; WIDTH_320 -> 320; else -> 20 }
        // Con 160 MHz, algunos móviles dan en el primer valor el centro de la mitad principal y en el segundo el de todo.
        val center = when { width == 20 -> r.frequency; width == 160 && r.centerFreq1 > 0 -> r.centerFreq1; r.centerFreq0 > 0 -> r.centerFreq0; else -> r.frequency }
        val (security, weak) = Wifi.security(r.capabilities.orEmpty())
        val band = Band.of(r.frequency)
        return WifiNet(r.SSID.orEmpty(), r.BSSID.orEmpty(), r.level, r.frequency, center, width, if (Build.VERSION.SDK_INT >= 30) Wifi.standard(r.wifiStandard, band) else "",
            security, weak, System.currentTimeMillis() - SystemClock.elapsedRealtime() + r.timestamp / 1000)
    }

    @Suppress("DEPRECATION") // lo que la sustituye solo avisa de cambios y aquí hace falta la señal cada segundo
    fun link(): Link? {
        val i = wifi.connectionInfo ?: return null
        // Sin permiso de ubicación, Android oculta el nombre y el identificador de la red (networkId = -1), pero no la señal.
        if (i.supplicantState != SupplicantState.COMPLETED || i.rssi <= -127) return null
        val cm = c.getSystemService(ConnectivityManager::class.java)
        val p = cm.allNetworks.firstOrNull { cm.getNetworkCapabilities(it)?.run { hasTransport(NetworkCapabilities.TRANSPORT_WIFI) && !hasTransport(NetworkCapabilities.TRANSPORT_VPN) } == true }?.let(cm::getLinkProperties)
        val new = Build.VERSION.SDK_INT >= 29
        return Link(i.ssid.orEmpty().removeSurrounding("\"").takeIf { it != WifiManager.UNKNOWN_SSID }.orEmpty(), i.bssid.orEmpty(), i.rssi, i.frequency, if (new) i.rxLinkSpeedMbps else -1, if (new) i.txLinkSpeedMbps else i.linkSpeed,
            if (Build.VERSION.SDK_INT >= 30) i.wifiStandard else 0,
            p?.linkAddresses?.map { it.address }?.let { a -> a.firstOrNull { it.address.size == 4 } ?: a.firstOrNull() }?.hostAddress.orEmpty(),
            p?.routes?.filter { it.isDefaultRoute && it.gateway?.isAnyLocalAddress == false }?.mapNotNull { it.gateway }?.minByOrNull { it.address.size }?.hostAddress.orEmpty(), p?.dnsServers?.joinToString { it.hostAddress.orEmpty() }.orEmpty())
    }

    private companion object { const val WIDTH_320 = 5 }
}
