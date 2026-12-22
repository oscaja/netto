// Dispositivos conectados a la red local: a quién preguntar, qué responde y cuáles son nuevos. Sin nada de Android, para poder probarlo.
package io.github.oscaja.netto

import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket
import java.net.SocketTimeoutException
import java.net.URI
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import org.json.JSONArray
import org.json.JSONObject

/** Lo encontrado en una dirección. ids son sus señas fijas: sin ninguna no se puede saber si ya estaba antes. */
class Found(val ip: String, val name: String, val maker: String, val ids: Set<String>, val router: Boolean = false, val self: Boolean = false, val mac: String = "")

class Neighbor(val ip: String, val name: String, val maker: String, val ids: Set<String>, val seen: Long, val known: Boolean)

enum class Presence(val label: String) { NEW("Nuevo"), HERE("Conectado"), AWAY("No está ahora") }

class Seen(val ip: String, val name: String, val maker: String, val presence: Presence, val role: String, val identified: Boolean, val mac: String = "")

/** Una línea de la tabla de vecinos del sistema. fresh: el equipo ha contestado hace unos segundos. */
class Arp(val ip: String, val mac: String, val fresh: Boolean)

object Lan {
    private const val MONTH = 30L * 24 * 3600 * 1000

    fun number(ip: String): Long = ip.split(".").fold(0L) { n, part -> n * 256 + part.toLong() }
    fun text(n: Long) = listOf(24, 16, 8, 0).joinToString(".") { (n shr it and 255).toString() }

    fun isPrivate(ip: String): Boolean {
        val n = number(ip)
        return n shr 24 == 10L || n shr 20 == (172L shl 4) + 1 || n shr 16 == (192L shl 8) + 168
    }

    /** Las direcciones que se prueban. En redes de más de 1022, solo las 254 cercanas: el segundo valor es false. */
    fun addresses(ip: String, prefix: Int): Pair<List<String>, Boolean> {
        if (!isPrivate(ip) || prefix !in 8..30) return emptyList<String>() to true
        val whole = prefix >= 22
        val mask = 0xFFFFFFFFL shl (32 - if (whole) prefix else 24) and 0xFFFFFFFFL
        val first = number(ip) and mask
        val last = first or mask.inv() and 0xFFFFFFFFL
        return (first + 1 until last).map(::text) to whole
    }

    // --- Preguntas y respuestas ---

    /** Pregunta por el nombre de una dirección. La entienden el router (DNS) y los equipos que se anuncian solos (mDNS). */
    fun nameQuery(ip: String, id: Int): ByteArray {
        val out = ByteArrayOutputStream()
        for (n in listOf(id, 0x0100, 1, 0, 0, 0)) { out.write(n shr 8 and 255); out.write(n and 255) }
        for (part in ip.split(".").reversed() + listOf("in-addr", "arpa")) { out.write(part.length); out.write(part.toByteArray()) }
        out.write(byteArrayOf(0, 0, 12, 0, 1))
        return out.toByteArray()
    }

    /** El nombre de la respuesta, o null si no trae ninguno o está mal formada. */
    fun parseName(data: ByteArray, length: Int): String? = try {
        fun u16(p: Int) = (data[p].toInt() and 255 shl 8) or (data[p + 1].toInt() and 255)
        fun name(start: Int): Pair<String, Int> {
            var p = start; var after = -1; var jumps = 0
            val parts = ArrayList<String>()
            while (true) {
                require(p < length)
                val n = data[p].toInt() and 255
                if (n == 0) { if (after < 0) after = p + 1; break }
                if (n >= 192) { require(++jumps < 10); if (after < 0) after = p + 2; p = u16(p) and 0x3FFF; continue }
                require(n < 64 && p + 1 + n <= length)
                parts += String(data, p + 1, n, Charsets.UTF_8); p += n + 1
            }
            return parts.joinToString(".") to after
        }
        var p = 12
        repeat(u16(4)) { p = name(p).second + 4 }
        var found: String? = null
        for (i in 0 until u16(6)) {
            p = name(p).second
            val type = u16(p); val size = u16(p + 8)
            if (type == 12) { found = name(p + 10).first; break }
            p += 10 + size
        }
        found?.takeIf { it.isNotEmpty() }
    } catch (_: RuntimeException) { null }

    /** Pregunta a un equipo con Windows o Samba su nombre y su dirección física. */
    fun netbiosQuery(): ByteArray = byteArrayOf(0x4E, 0x54, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 32) + "CKAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA".toByteArray() + byteArrayOf(0, 0, 0x21, 0, 1)

    fun parseNetbios(data: ByteArray, length: Int): Pair<String, String>? {
        val start = 56
        if (length <= start) return null
        val count = data[start].toInt() and 255
        val mac = start + 1 + count * 18
        if (length < mac + 6) return null
        val name = (0 until count).map { start + 1 + it * 18 }.firstOrNull { data[it + 15].toInt() == 0 && data[it + 16].toInt() and 0x80 == 0 }?.let { String(data, it, 15, Charsets.ISO_8859_1).trim() }.orEmpty()
        return name to (0 until 6).joinToString(":") { "%02X".format(data[mac + it]) }
    }

    fun header(text: String, name: String) = Regex("(?im)^$name:[ \\t]*(.*?)\\s*$").find(text)?.groupValues?.get(1).orEmpty()
    fun tag(xml: String, name: String) = clean(Regex("<$name>\\s*([^<]*?)\\s*</$name>").find(xml)?.groupValues?.get(1).orEmpty().replace("&quot;", "\"").replace("&apos;", "'").replace("&lt;", "<").replace("&gt;", ">").replace("&amp;", "&"))

    /** Los nombres los escribe cada equipo: se quita lo que no se puede leer y se acortan. */
    fun clean(name: String) = name.filter { !it.isISOControl() && Character.getType(it) != Character.FORMAT.toInt() }.trim().take(60)

    /** Quita el final que añaden las redes. Vacío si el nombre es solo la dirección. */
    fun short(name: String): String {
        val s = clean(name).trimEnd('.').replace(Regex("(?i)\\.(local|lan|home|localdomain|fritz\\.box|home\\.arpa)$"), "")
        return if (Regex("(?i)(ip-?|host-?|dhcp-?)?\\d{1,3}([.-]\\d{1,3}){3}(\\..*)?").matches(s)) "" else s
    }

    /** Hay equipos que cambian de nombre cada poco para no ser reconocidos: ese nombre no sirve como seña. */
    fun lasting(name: String) = name.isNotEmpty() && !Regex("(?i)(android[-_])?[0-9a-f]{8,}|[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}").matches(name)

    fun privateMac(mac: String) = mac.length > 1 && mac[1].uppercaseChar() in "26AE"

    // --- Dirección física, solo con Shizuku ---

    /** Lee la salida de «ip neigh» y se queda con las de esa tarjeta que tienen MAC. */
    fun parseArp(text: String, card: String): List<Arp> = text.lines().mapNotNull { line ->
        val w = line.trim().split(Regex("\\s+"))
        val mac = w.getOrNull(w.indexOf("lladdr") + 1).orEmpty().uppercase()
        if (w.size < 6 || w[1] != "dev" || w[2] != card || "lladdr" !in w || w.last() == "FAILED" || !Regex("([0-9A-F]{2}:){5}[0-9A-F]{2}").matches(mac) || mac == "00:00:00:00:00:00") null
        else Arp(w[0], mac, w.last() == "REACHABLE")
    }

    /** El fabricante de cada MAC, de una lista con un nombre, un tabulador y sus prefijos de seis cifras por línea. */
    fun makers(lines: Sequence<String>, macs: Collection<String>): Map<String, String> {
        val wanted = macs.filterNot(::privateMac).groupBy { it.replace(":", "").take(6) }
        val result = HashMap<String, String>()
        for (line in lines) {
            val tab = line.indexOf('\t')
            for (i in tab + 1..line.length - 6 step 6) wanted[line.substring(i, i + 6)]?.forEach { result[it] = line.substring(0, tab) }
        }
        return result
    }

    /** Añade la MAC a lo encontrado, y los equipos que han contestado al sistema pero no a Netto. */
    fun withMacs(found: List<Found>, table: List<Arp>, addresses: Collection<String>, makers: Map<String, String>): List<Found> {
        val macs = table.associateBy { it.ip }
        val here = found.map { it.ip }.toSet()
        val silent = table.filter { it.fresh && it.ip !in here && it.ip in addresses }.map { Found(it.ip, "", "", emptySet()) }
        val all = found + silent
        // Detrás de un repetidor, varios equipos salen con la misma MAC: entonces no sirve para distinguirlos.
        val times = all.filter { !it.self }.mapNotNull { macs[it.ip]?.mac }.groupingBy { it }.eachCount()
        return all.map { f ->
            val mac = macs[f.ip]?.mac
            if (f.self || mac == null) f
            else Found(f.ip, f.name, f.maker.ifEmpty { if (privateMac(mac)) "Dirección privada" else makers[mac].orEmpty() }, if (times[mac] == 1) f.ids + (ARP + mac) else f.ids, f.router, mac = mac)
        }
    }

    // --- Qué es nuevo ---

    private const val ARP = "arp:"
    private fun onlyMac(ids: Set<String>) = ids.isNotEmpty() && ids.all { it.startsWith(ARP) }

    /** Devuelve lo que se enseña y lo que se guarda. before es null la primera vez: entonces todo queda como conocido. macs: esta vez se han podido leer. */
    fun compare(before: List<Neighbor>?, found: List<Found>, now: Long, macs: Boolean = false): Pair<List<Seen>, List<Neighbor>> {
        // La primera vez que se leen las MAC, lo que antes no se podía identificar no es nuevo: ya estaba, pero sin señas.
        val firstMacs = macs && before.orEmpty().none { o -> o.ids.any { it.startsWith(ARP) } }
        val left = before.orEmpty().filter { now - it.seen < MONTH }.toMutableList()
        val shown = ArrayList<Seen>(); val keep = ArrayList<Neighbor>()
        for (f in found.sortedWith(compareBy<Found> { !it.self }.thenBy { !it.router }.thenBy { number(it.ip) })) {
            val role = if (f.self) "Este móvil" else if (f.router) "Router" else ""
            if (f.self) { shown += Seen(f.ip, f.name, f.maker, Presence.HERE, role, true); continue }
            val ids = if (f.router) f.ids + "router" else f.ids
            val old = left.filter { o -> o.ids.any { it in ids } }
            left -= old.toSet()
            val name = f.name.ifEmpty { old.firstOrNull { it.name.isNotEmpty() }?.name.orEmpty() }
            val maker = f.maker.ifEmpty { old.firstOrNull { it.maker.isNotEmpty() }?.maker.orEmpty() }
            val known = before == null || f.router || old.any { it.known } || firstMacs && onlyMac(ids)
            shown += Seen(f.ip, name, maker, if (ids.isNotEmpty() && !known) Presence.NEW else Presence.HERE, role, ids.isNotEmpty(), f.mac)
            if (ids.isNotEmpty()) keep += Neighbor(f.ip, name, maker, ids + old.flatMap { it.ids }, now, known)
        }
        for (o in left.sortedByDescending { it.seen }) {
            // Sin leer las MAC no se puede saber si quien solo se reconoce por ella está o no.
            if (macs || !onlyMac(o.ids)) shown += Seen(o.ip, o.name, o.maker, Presence.AWAY, "", true, o.ids.firstOrNull { it.startsWith(ARP) }?.removePrefix(ARP).orEmpty())
            keep += o
        }
        return shown.sortedBy { if (it.presence == Presence.NEW) 0 else if (it.presence == Presence.HERE) 1 else 2 } to keep
    }
}

/** La lista de cada red. Se guarda dentro de la aplicación y no sale de ella. */
class LanStore(private val file: File) {
    private fun all() = try { JSONObject(file.readText()) } catch (_: Exception) { JSONObject() }

    fun read(network: String): List<Neighbor>? {
        val list = all().optJSONArray(network) ?: return null
        return (0 until list.length()).map { list.getJSONObject(it) }.map { o ->
            val ids = o.getJSONArray("ids")
            Neighbor(o.getString("ip"), o.getString("nombre"), o.getString("fabricante"), (0 until ids.length()).map { ids.getString(it) }.toSet(), o.getLong("visto"), o.getBoolean("conocido"))
        }
    }

    fun write(network: String, list: List<Neighbor>) {
        val array = JSONArray()
        for (n in list) array.put(JSONObject().put("ip", n.ip).put("nombre", n.name).put("fabricante", n.maker).put("ids", JSONArray(n.ids.toList())).put("visto", n.seen).put("conocido", n.known))
        file.writeText(all().put(network, array).toString())
    }

    fun forget(network: String) { file.writeText(all().also { it.remove(network) }.toString()) }
}

/** Busca en la red propia. tcp y udp crean conexiones atadas al wifi, para no salir por los datos móviles ni por una VPN. */
class LanSearch(private val tcp: () -> Socket, private val udp: () -> DatagramSocket, private val card: NetworkInterface?) {
    private class Upnp(val id: String, val name: String, val maker: String)

    fun run(own: String, router: String, addresses: List<String>, cancel: Cancel, progress: (Int, Int) -> Unit): List<Found> {
        val upnp = ConcurrentHashMap<String, Upnp>()
        val found = ConcurrentHashMap<String, Found>()
        val done = AtomicInteger()
        val pool = Executors.newFixedThreadPool(48)
        try {
            val announcements = pool.submit { announced(cancel).forEach { (ip, answer) -> if (ip in addresses) upnp[ip] = answer } }
            for (ip in addresses) if (ip != own) pool.execute {
                if (!cancel.cancelled) {
                    if (answers(ip, ip == router)) found[ip] = identify(ip, router)
                    progress(done.incrementAndGet(), addresses.size)
                }
            }
            pool.shutdown()
            while (!pool.awaitTermination(200, TimeUnit.MILLISECONDS)) cancel.check()
            cancel.check()
            try { announcements.get() } catch (_: java.util.concurrent.ExecutionException) { }
        } finally { pool.shutdownNow() }
        // Hay televisores y altavoces que solo contestan a esta pregunta.
        for ((ip, u) in upnp) if (ip != own) {
            val f = found[ip] ?: identify(ip, router)
            found[ip] = Found(ip, u.name.ifEmpty { f.name }, u.maker.ifEmpty { f.maker }, if (u.id.isEmpty()) f.ids else f.ids + "uuid:${u.id}", f.router)
        }
        return found.values + Found(own, "", "", emptySet(), self = true)
    }

    private fun answers(ip: String, router: Boolean): Boolean {
        val address = InetAddress.getByName(ip)
        try { if (if (card == null) address.isReachable(700) else address.isReachable(card, 0, 700)) return true } catch (_: IOException) { }
        // Quien rechaza la conexión también está ahí.
        for (port in if (router) listOf(80, 443, 53) else listOf(445, 62078, 80)) try {
            tcp().use { it.connect(InetSocketAddress(address, port), 400) }
            return true
        } catch (e: IOException) { if (e.message.orEmpty().contains("refused", true)) return true }
        return false
    }

    private fun ask(ip: String, port: Int, query: ByteArray): Pair<ByteArray, Int>? = try {
        udp().use { s ->
            s.soTimeout = 700
            s.send(DatagramPacket(query, query.size, InetAddress.getByName(ip), port))
            val p = DatagramPacket(ByteArray(2048), 2048)
            s.receive(p)
            if (p.address.hostAddress == ip) p.data to p.length else null
        }
    } catch (_: IOException) { null }

    private fun identify(ip: String, router: String): Found {
        val netbios = ask(ip, 137, Lan.netbiosQuery())?.let { (d, n) -> Lan.parseNetbios(d, n) }
        val names = listOfNotNull(ask(ip, 5353, Lan.nameQuery(ip, 0)), if (router.isEmpty()) null else ask(router, 53, Lan.nameQuery(ip, 1)))
            .mapNotNull { (d, n) -> Lan.parseName(d, n) }.map(Lan::short).toMutableList()
        netbios?.let { names += Lan.clean(it.first) }
        val good = names.filter { it.isNotEmpty() }
        val mac = netbios?.second.orEmpty().takeIf { it != "00:00:00:00:00:00" }.orEmpty()
        val ids = good.filter(Lan::lasting).map { "nombre:${it.lowercase()}" }.toMutableSet()
        if (mac.isNotEmpty()) ids += "mac:$mac"
        return Found(ip, good.firstOrNull().orEmpty(), if (Lan.privateMac(mac)) "Dirección privada" else "", ids, ip == router)
    }

    /** Pregunta a todos a la vez por UPnP: contestan televisores, altavoces, consolas y muchos routers. */
    private fun announced(cancel: Cancel): Map<String, Upnp> {
        val pages = LinkedHashMap<String, Pair<String, String>>()
        try {
            udp().use { s ->
                val query = "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: upnp:rootdevice\r\n\r\n".toByteArray()
                repeat(2) { s.send(DatagramPacket(query, query.size, InetAddress.getByName("239.255.255.250"), 1900)) }
                val end = System.nanoTime() + 3_500_000_000
                while (!cancel.cancelled && pages.size < 300) {
                    s.soTimeout = ((end - System.nanoTime()) / 1_000_000).toInt().also { if (it <= 0) return@use }
                    val p = DatagramPacket(ByteArray(2048), 2048)
                    s.receive(p)
                    val text = String(p.data, 0, p.length, Charsets.UTF_8)
                    pages.putIfAbsent(p.address.hostAddress.orEmpty(), Lan.header(text, "USN").substringBefore("::").removePrefix("uuid:").take(80) to Lan.header(text, "LOCATION"))
                }
            }
        } catch (_: SocketTimeoutException) { } catch (_: IOException) { }
        return pages.mapValues { (ip, answer) ->
            val xml = if (cancel.cancelled) "" else page(ip, answer.second)
            Upnp(answer.first, Lan.tag(xml, "friendlyName"), Lan.tag(xml, "manufacturer"))
        }
    }

    /** Lee la ficha de un equipo, solo si está en él mismo. */
    private fun page(ip: String, location: String): String = try {
        val uri = URI(location)
        if (uri.scheme != "http" || uri.host != ip) "" else tcp().use { s ->
            s.connect(InetSocketAddress(ip, if (uri.port < 0) 80 else uri.port), 1500); s.soTimeout = 1500
            s.getOutputStream().write("GET ${uri.rawPath.ifEmpty { "/" }}${uri.rawQuery?.let { "?$it" } ?: ""} HTTP/1.0\r\nHost: $ip\r\nConnection: close\r\n\r\n".toByteArray())
            val out = ByteArrayOutputStream(); val buffer = ByteArray(4096); val end = System.nanoTime() + 3_000_000_000
            while (out.size() < 65536 && System.nanoTime() < end) { val n = s.getInputStream().read(buffer); if (n < 0) break; out.write(buffer, 0, n) }
            String(out.toByteArray(), Charsets.UTF_8)
        }
    } catch (_: Exception) { "" }
}
