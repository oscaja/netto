// Analizador wifi: canales, señal y recomendación. Sin nada de Android, para poder probarlo.
package io.github.oscaja.netto

import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow

enum class Band(val label: String, val from: Int, val to: Int, val candidates: List<Int>) {
    GHZ2("2,4 GHz", 2400, 2500, listOf(1, 6, 11)),
    // Los canales 52 a 144 comparten uso con radares: el router puede tener que abandonarlos, así que no se recomiendan.
    GHZ5("5 GHz", 5150, 5895, listOf(36, 40, 44, 48, 149, 153, 157, 161)),
    // Los canales donde los equipos buscan primero, dentro de la parte de la banda permitida en Europa.
    GHZ6("6 GHz", 5925, 7125, listOf(5, 21, 37, 53, 69, 85));

    fun frequency(channel: Int) = when (this) { GHZ2 -> if (channel == 14) 2484 else 2407 + channel * 5; GHZ5 -> 5000 + channel * 5; GHZ6 -> if (channel == 2) 5935 else 5950 + channel * 5 }

    fun channel(frequency: Int) = when (this) { GHZ2 -> if (frequency == 2484) 14 else (frequency - 2407) / 5; GHZ5 -> (frequency - 5000) / 5; GHZ6 -> if (frequency == 5935) 2 else (frequency - 5950) / 5 }

    companion object { fun of(frequency: Int) = entries.firstOrNull { frequency in it.from..it.to } }
}

/** Una red vista en un escaneo. frequency es la del canal principal y center la del centro de todo lo que ocupa, en MHz. */
class WifiNet(val name: String, val bssid: String, val dbm: Int, val frequency: Int, val center: Int, val width: Int, val standard: String, val security: String, val weak: Boolean, val seen: Long) {
    val band = Band.of(frequency)
    val channel = band?.channel(frequency) ?: 0
    val label get() = name.ifEmpty { "Red oculta" }
}

class Advice(val band: Band, val best: Int, val current: Int?, val change: Boolean, val text: String)

object Wifi {
    fun level(dbm: Int) = if (dbm >= -60) "Buena" else if (dbm >= -75) "Normal" else "Débil"

    /** Parte de un canal de 20 MHz que pisa la red, de 0 a 1. */
    fun overlap(net: WifiNet, frequency: Int): Double =
        max(0.0, min(net.center + net.width / 2.0, frequency + 10.0) - max(net.center - net.width / 2.0, frequency - 10.0)) / 20

    /** Cuánto molestan las redes en un canal: pesan más las que llegan con más fuerza. */
    fun load(nets: List<WifiNet>, frequency: Int) = nets.sumOf { 10.0.pow((it.dbm + 95) / 20.0) * overlap(it, frequency) }

    /** El canal con menos molestias de una banda. own es el nombre de tu red: no se cuenta a sí misma. */
    fun advise(all: List<WifiNet>, band: Band, own: String?, ownFrequency: Int?): Advice {
        val nets = all.filter { it.band == band && (own.isNullOrEmpty() || it.name != own) }
        val best = band.candidates.minBy { load(nets, band.frequency(it)) }
        fun over(channel: Int) = nets.count { overlap(it, band.frequency(channel)) > 0 }
        fun others(n: Int) = if (n == 0) "no lo usa ninguna otra red" else if (n == 1) "lo pisa 1 red" else "lo pisan $n redes"
        val current = ownFrequency?.takeIf { Band.of(it) == band }?.let(band::channel)
        val now = current?.let { load(nets, band.frequency(it)) } ?: 0.0
        // Igual que en Windows: muchos routers vendidos en Europa no llegan a los canales 149 a 161.
        val low = band.candidates.filter { it < 149 }.minBy { load(nets, band.frequency(it)) }
        val other = if (band != Band.GHZ5 || best < 149 || best == current) "" else " Muchos routers europeos no ofrecen del 149 al 161. Si el tuyo tampoco, " +
            (if (current != null && now < load(nets, band.frequency(low)) * 1.3) "sigue en el $current." else "usa el $low.")
        if (current == null) return Advice(band, best, null, false, "El más libre es el canal $best: ${others(over(best))}.$other")
        val then = load(nets, band.frequency(best))
        val change = current != best && now > 0 && now >= then * 1.3
        return Advice(band, best, current, change, if (change) "Mejor el canal $best que el tuyo, el $current. El $best ${others(over(best))}; el tuyo ${others(over(current))}.$other"
            else "Tu canal, el $current, ya es bueno: ${others(over(current))}.")
    }

    /** De lo que anuncia la red a su nombre conocido. El segundo valor avisa de que es insegura. */
    fun security(capabilities: String): Pair<String, Boolean> {
        val c = capabilities.uppercase()
        return when {
            "EAP" in c -> (if ("SUITE_B" in c) "WPA3 Empresa" else "WPA Empresa") to false
            "SAE" in c -> (if ("PSK" in c.replace("SAE", "")) "WPA2/WPA3" else "WPA3") to false
            "PSK" in c -> if ("RSN" in c || "WPA2" in c) (if ("[WPA-" in c) "WPA/WPA2" else "WPA2") to false else "WPA, antigua" to true
            "WEP" in c -> "WEP, insegura" to true
            "OWE_TRANSITION" in c -> "Abierta" to true
            "OWE" in c -> "Abierta con cifrado" to false
            else -> "Abierta" to true
        }
    }

    fun standard(n: Int, band: Band?) = when (n) { 1 -> "Anterior a Wi-Fi 4"; 4 -> "Wi-Fi 4"; 5 -> "Wi-Fi 5"; 6 -> if (band == Band.GHZ6) "Wi-Fi 6E" else "Wi-Fi 6"; 7 -> "WiGig"; 8 -> "Wi-Fi 7"; else -> "" }
}

/** La señal de cada red en los últimos minutos. */
class SignalHistory(private val keep: Long = 5 * 60_000) {
    private val points = HashMap<String, ArrayList<Pair<Long, Int>>>()
    fun add(key: String, time: Long, dbm: Int) {
        val list = points.getOrPut(key) { ArrayList() }
        if (list.isEmpty() || time > list.last().first) list += time to dbm
        list.removeAll { it.first < time - keep }
    }
    fun of(key: String): List<Pair<Long, Int>> = points[key].orEmpty()
}
