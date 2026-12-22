// Test de velocidad de la conexión, con los servidores públicos de LibreSpeed. Igual que en Netto para Windows.
package io.github.oscaja.netto

import java.io.IOException
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URI
import java.net.URL
import java.util.Collections
import java.util.concurrent.CancellationException
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong
import kotlin.concurrent.thread
import org.json.JSONArray

class SpeedServer(val name: String, val down: URL, val up: URL) { @Volatile var latency = -1 }

object Speed {
    private const val LIST = "https://librespeed.org/backend-servers/servers.php"
    private const val PER_SERVER = 6
    private const val FIRST_PART = 25_000
    private const val MAX_PART = 2_000_000 // hay servidores que no aceptan envíos mayores
    private const val MAX_SERVERS = 4
    private const val SECONDS = 8.0

    /** Tope de datos en cada sentido: en conexiones muy rápidas la medición termina antes. */
    const val MAX = 300_000_000L
    const val MAX_METERED = 50_000_000L

    fun mbps(bytes: Long, seconds: Double) = if (seconds <= 0) 0.0 else bytes * 8 / seconds / 1_000_000

    fun text(mbps: Double): String = String.format(spanish, if (mbps < 10) "%.1f" else "%.0f", mbps)

    /** Orientación según lo que piden los servicios de vídeo: unos 5 Mbps en HD y 25 en 4K. */
    fun describe(down: Double, up: Double) = when {
        down < 5 -> "Bajada lenta: el vídeo en HD puede pararse."
        down < 25 -> "Bajada suficiente para navegar y ver vídeo en HD."
        down < 100 -> "Buena bajada: permite ver vídeo en 4K."
        else -> "Bajada muy buena: permite varios vídeos en 4K a la vez."
    } + if (up < 3) " La subida es baja para videollamadas y copias en la nube." else ""

    /** Lee la lista de servidores. Solo admite direcciones https. */
    fun parse(json: String): List<SpeedServer> {
        val list = JSONArray(json)
        return (0 until list.length()).mapNotNull { i ->
            try {
                val o = list.getJSONObject(i)
                val server = o.getString("server").let { if (it.startsWith("//")) "https:$it" else it }
                val root = URI(server.trimEnd('/') + "/")
                val down = root.resolve(o.getString("dlURL")); val up = root.resolve(o.getString("ulURL"))
                if (listOf(root, down, up).any { it.scheme != "https" || it.host == null || it.host != root.host }) null
                else SpeedServer(o.getString("name"), down.toURL(), up.toURL())
            } catch (_: Exception) { null }
        }
    }

    private fun open(url: URL, timeout: Int = 8000) = (url.openConnection() as HttpURLConnection).apply { connectTimeout = timeout; readTimeout = timeout; useCaches = false }

    /** Los servidores más cercanos que responden bien. Usar varios evita medir el límite de uno solo. */
    fun choose(cancel: Cancel): List<SpeedServer> {
        val servers = parse(open(URL(LIST)).inputStream.bufferedReader().use { it.readText() })
        servers.map { s -> thread { s.latency = latency(s.down.host) } }.forEach { it.join() }
        val chosen = ArrayList<SpeedServer>()
        for (server in servers.filter { it.latency > 0 }.sortedBy { it.latency }) {
            cancel.check()
            val c = open(URL("${server.down}?ckSize=1"), 3000)
            try { if (c.responseCode == 200) chosen.add(server) } catch (_: IOException) { } finally { c.disconnect() }
            if (chosen.size == MAX_SERVERS) break
        }
        if (chosen.isEmpty()) throw IOException("ningún servidor de medición responde.")
        return chosen
    }

    /** Milisegundos que tarda en abrirse una conexión. -1 si no responde. */
    private fun latency(host: String): Int = try {
        val all = InetAddress.getAllByName(host)
        val address = InetSocketAddress(all.firstOrNull { it.address.size == 4 } ?: all[0], 443)
        val times = List(3) { val start = System.nanoTime(); Socket().use { it.connect(address, 1500) }; (System.nanoTime() - start) / 1e6 }
        maxOf(1, Math.round(times.sorted()[1]).toInt())
    } catch (_: IOException) { -1 }

    /** Mide en Mbps con varias conexiones a la vez. Descarta el arranque, que siempre es más lento. */
    fun measure(servers: List<SpeedServer>, upload: Boolean, max: Long, cancel: Cancel, progress: (Double) -> Unit): Double {
        val total = AtomicLong(); val failed = AtomicInteger(); val stop = Cancel()
        val open = Collections.synchronizedSet(HashSet<HttpURLConnection>())
        var error: Exception? = null
        val workers = List(servers.size * PER_SERVER) { n -> thread {
            val server = servers[n % servers.size]
            val buffer = ByteArray(65536)
            var part = FIRST_PART
            try {
                while (!stop.cancelled) {
                    val c = open(if (upload) server.up else URL("${server.down}?ckSize=100"))
                    open.add(c)
                    try {
                        if (upload) {
                            // Cada envío dura una fracción de segundo y solo cuenta cuando el servidor lo confirma.
                            val start = System.nanoTime()
                            c.requestMethod = "POST"; c.doOutput = true
                            c.setRequestProperty("Content-Type", "application/octet-stream")
                            c.setFixedLengthStreamingMode(part)
                            c.outputStream.use { out ->
                                var left = part
                                while (left > 0) { stop.check(); val size = minOf(left, buffer.size); out.write(buffer, 0, size); left -= size }
                            }
                            if (c.responseCode !in 200..299) throw IOException("el servidor ha respondido ${c.responseCode}.")
                            c.inputStream.use { while (it.read(buffer) >= 0) { } }
                            total.addAndGet(part.toLong())
                            if (System.nanoTime() - start < 150_000_000) part = minOf(MAX_PART, part * 2)
                        } else c.inputStream.use { while (!stop.cancelled) { val read = it.read(buffer); if (read < 0) break; total.addAndGet(read.toLong()) } }
                    } finally { open.remove(c); if (!upload) c.disconnect() }
                }
            } catch (_: CancellationException) {
            } catch (e: Exception) { if (!stop.cancelled) { failed.incrementAndGet(); error = e } }
        } }
        val begin = System.nanoTime()
        var startBytes = 0L; var startTime = 0.0; var warm = false; var speed = 0.0
        while (true) {
            Thread.sleep(100)
            val now = (System.nanoTime() - begin) / 1e9
            val bytes = total.get()
            speed = mbps(bytes - startBytes, now - startTime)
            progress(speed)
            if (cancel.cancelled || failed.get() * 2 > workers.size || bytes >= max || now >= SECONDS) break
            if (!warm && now >= SECONDS * 0.15) { warm = true; startBytes = bytes; startTime = now }
        }
        stop.cancel()
        synchronized(open) { open.toList() }.forEach { try { it.disconnect() } catch (_: Exception) { } }
        workers.forEach { it.join(500) }
        cancel.check()
        // Con más de la mitad de las conexiones caídas, la velocidad saldría más baja que la real.
        if (failed.get() * 2 > workers.size || total.get() == 0L) throw error ?: IOException("el servidor de medición no responde.")
        return speed
    }
}
