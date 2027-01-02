package io.github.oscaja.netto

import java.io.File
import java.nio.file.Files
import org.junit.After
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test

class NettoTest {
    private lateinit var root: File
    private val now = System.currentTimeMillis()
    private val old = now - 30L * 24 * 3600 * 1000

    @Before fun start() { root = Files.createTempDirectory("netto").toFile() }
    @After fun end() { root.deleteRecursively() }

    private fun file(path: String, content: String = "x", time: Long = old) = File(root, path).apply { parentFile!!.mkdirs(); writeText(content); setLastModified(time) }
    private fun names(items: List<Item>) = items.map { it.file.relativeTo(root).path }.toSet()

    @Test fun `solo limpia lo que toca`() {
        file("Download/a.tmp"); file("Download/nuevo.tmp", time = now); file("Download/video.mp4.crdownload"); file("Download/app.apk"); file("Documents/carta.txt")
        file("DCIM/.thumbnails/1.jpg"); file("DCIM/.thumbnails/.nomedia"); file("DCIM/Camera/1.jpg"); file("otra/.thumbnails/2.jpg")
        file("DCIM/.trashed-1700000000-foto.jpg"); file("Android/data/x/b.tmp"); file("Netto/Papelera/1/archivo/c.tmp"); file("DCIM/.pending-17-x.jpg")
        val c = Cleaner.analyze(listOf(root), now, Cancel())
        assertEquals(setOf("Download/a.tmp", "Download/video.mp4.crdownload"), names(c[0].items))
        assertEquals(setOf("DCIM/.thumbnails/1.jpg"), names(c[1].items))
        assertEquals(setOf("Download/app.apk"), names(c[2].items))
        assertEquals(setOf("DCIM/.trashed-1700000000-foto.jpg"), names(c[3].items))
    }

    @Test fun `no borra lo que ha cambiado ni sigue enlaces`() {
        val a = file("a.tmp"); val b = file("b.tmp")
        val items = listOf(Item(a), Item(b))
        b.writeText("otro contenido")
        val r = Storage.delete(items)
        assertFalse(a.exists()); assertTrue(b.exists()); assertEquals(1, r.failed)
        val outside = Files.createTempDirectory("fuera").toFile()
        try {
            File(outside, "c.tmp").apply { writeText("x"); setLastModified(old) }
            Files.createSymbolicLink(File(root, "enlace").toPath(), outside.toPath())
            Files.createSymbolicLink(File(root, "d.tmp").toPath(), File(outside, "c.tmp").toPath())
            val found = names(Cleaner.analyze(listOf(root), now + 30L * 24 * 3600 * 1000, Cancel())[0].items)
            assertEquals(setOf("b.tmp"), found)
        } finally { outside.deleteRecursively() }
    }

    @Test fun `duplicados comprueba el contenido y conserva una copia`() {
        val same = "a".repeat(100_000)
        val first = file("1.bin", same, old - 1000); val second = file("sub/2.bin", same); file("3.bin", "a".repeat(99_999) + "b"); file(".oculta/4.bin", same); file("Android/media/w/Backups/5.bin", same)
        val g = Storage.duplicates(listOf(root), 10, Cancel())
        assertEquals(listOf(listOf(first, second)), g.map { x -> x.map { it.file } })
        assertTrue(Storage.keepOne(g, g[0].toSet(), Cancel()).isEmpty())
        assertEquals(listOf(second), Storage.keepOne(g, setOf(g[0][1]), Cancel()).map { it.file })
        first.writeText("b".repeat(100_000)); first.setLastModified(old - 1000) // mismo tamaño y fecha, otro contenido
        assertTrue(Storage.keepOne(g, setOf(g[0][1]), Cancel()).isEmpty())
    }

    @Test fun `la papelera devuelve cada archivo a su sitio`() {
        val a = file("Movies/peli.mkv", "contenido")
        val trash = Trash(listOf(root))
        assertEquals(1, trash.move(listOf(Item(a))).done.size)
        assertFalse(a.exists())
        val t = trash.list().single()
        assertEquals(a, t.origin)
        file("Movies/peli.mkv", "otra")
        assertEquals("peli (1).mkv", trash.restore(t)!!.name)
        assertEquals("contenido", File(root, "Movies/peli (1).mkv").readText()); assertEquals("otra", a.readText())
        assertTrue(trash.list().isEmpty())
        trash.move(listOf(Item(a)))
        assertTrue(Storage.large(listOf(root), 1, Cancel()).none { it.file.path.contains("Papelera") })
        assertEquals(1, trash.delete(trash.list())); assertTrue(trash.list().isEmpty())
    }

    @Test fun `la papelera no escribe fuera del almacenamiento`() {
        file("Netto/Papelera/1/archivo/x.txt"); file("Netto/Papelera/1/origen.txt", root.path + "/../fuera.txt")
        assertTrue(Trash(listOf(root)).list().isEmpty())
    }

    @Test fun `el mapa suma las carpetas`() {
        file("A/1", "12345"); file("A/B/2", "123"); file("c", "1"); file("Android/data/x", "1234567890")
        val e = Storage.sizes(root, root, Cancel())
        assertEquals("A", e[0].file.name); assertEquals(8, e[0].size); assertEquals(2, e[0].files)
        assertEquals(0, e.single { it.file.name == "Android" }.size)
    }

    @Test fun `solo reconoce versiones de Android`() {
        val json = """[{"tag_name":"v9.0.0","body":"Windows"},{"tag_name":"android-v0.9.0","body":"a"},{"tag_name":"android-v0.10.0","body":"b"},{"tag_name":"android-v1.0.0","draft":true}]"""
        val r = Releases.parse(json)!!
        assertEquals("0.10.0", r.version); assertEquals("https://github.com/oscaja/netto/releases/tag/android-v0.10.0", r.page)
        assertNull(Releases.parse("""[{"tag_name":"v0.8.1"}]"""))
        assertTrue(Releases.compare("0.10.0", "0.9.9") > 0); assertEquals(0, Releases.compare("1.0", "1.0.0"))
    }

    @Test fun `solo descarga Netto de su propia versión y con suma`() {
        val base = "https://github.com/oscaja/netto/releases/download/android-v2.0.0/"
        fun json(apk: String) = """[{"tag_name":"android-v2.0.0","assets":[{"name":"Netto.apk","browser_download_url":"$apk"},{"name":"SHA256SUMS.txt","browser_download_url":"${base}SHA256SUMS.txt"}]}]"""
        assertEquals("${base}Netto.apk", Releases.parse(json("${base}Netto.apk"))!!.apk); assertEquals("${base}SHA256SUMS.txt", Releases.parse(json("x"))!!.sums)
        assertEquals("", Releases.parse(json("https://otro.example/Netto.apk"))!!.apk); assertEquals("", Releases.parse("""[{"tag_name":"android-v2.0.0"}]""")!!.apk)
        val sum = "ab".repeat(32)
        assertEquals(sum, Releases.checksum("$sum  Netto.apk\n")); assertNull(Releases.checksum("$sum  Netto.exe\n")); assertNull(Releases.checksum("abc  Netto.apk"))
    }

    @Test fun `la lista de la web sirve si GitHub limita las consultas`() {
        fun entry(t: String) = """<entry><link rel="alternate" type="text/html" href="https://github.com/oscaja/netto/releases/tag/$t"/><content type="html">&lt;a href="https://otro.example/android-v9.9.9"</content></entry>"""
        val r = Releases.parseFeed(entry("v0.11.0") + entry("android-v0.9.0") + entry("android-v0.10.0"))!!
        assertEquals("0.10.0", r.version); assertEquals("https://github.com/oscaja/netto/releases/download/android-v0.10.0/Netto.apk", r.apk)
        assertNull(Releases.parseFeed(entry("v0.11.0")))
    }

    @Test fun `segundo plano y sin usar solo señalan aplicaciones del usuario`() {
        fun app(pkg: String, hours: Long = 0, free: Boolean = false, system: Boolean = false, used: Long = 0, installed: Long = 0) = App(pkg, pkg, system, true, installed).apply { hidden = hours * 3_600_000; unlimited = free; lastUsed = used }
        assertEquals(listOf("mucho", "poco", "libre"), listOf(app("nada"), app("libre", free = true), app("poco", 1), app("android", 90, system = true), app("mucho", 30), app("netto", 9)).busy("netto").map { it.pkg })
        val now = 1000 * Device.DAY
        assertEquals(listOf("vieja"), listOf(app("vieja", used = now - 200 * Device.DAY), app("usada", used = now - Device.DAY), app("nueva", installed = now - Device.DAY), app("android", system = true), app("netto")).unused("netto", now).map { it.pkg })
    }

    @Test fun `el reparto por tipos nunca pasa de lo ocupado`() {
        val s = Storage.shares(100, 40, 30, 10, 5, 1, 20); assertEquals(listOf(30L, 10L, 5L, 1L, 4L, 10L, 40L), listOf(s.apps, s.photos, s.videos, s.audio, s.others, s.system, s.free))
        val t = Storage.shares(100, 60, 35, 10, 5, 1, 20); assertEquals(20L, t.apps); assertEquals(0L, t.system)
    }

    @Test fun `los servidores de velocidad deben usar https y su propio dominio`() {
        val json = """[{"name":"A","server":"//a.example/","dlURL":"garbage.php","ulURL":"empty.php"},{"name":"B","server":"http://b.example","dlURL":"d","ulURL":"u"},{"name":"C","server":"https://c.example","dlURL":"https://otro.example/d","ulURL":"u"},{"name":"D"}]"""
        val s = Speed.parse(json).single()
        assertEquals("https://a.example/garbage.php", s.down.toString())
        assertEquals(8.0, Speed.mbps(1_000_000, 1.0), 0.0)
    }

    @Test fun `cifras e historial`() {
        assertEquals("999 B", bytes(999)); assertEquals("1,5 GB", bytes(1_500_000_000)); assertEquals("1 archivo", count(1, "archivo", "archivos"))
        val h = History(File(root, "h.txt")); h.add("uno\nx"); h.add("dos")
        assertEquals(listOf("dos", "uno x"), h.read().map { it.second }); h.clear(); assertTrue(h.read().isEmpty())
    }

    private fun net(name: String, dbm: Int, channel: Int, band: Band = Band.GHZ2, width: Int = 20, center: Int = band.frequency(channel)) = WifiNet(name, "$name$channel", dbm, band.frequency(channel), center, width, "", "", false, 0)

    @Test fun `canales y bandas`() {
        assertEquals(listOf(1, 13, 14), listOf(2412, 2472, 2484).map(Band.GHZ2::channel)); assertEquals(Band.GHZ5, Band.of(5180)); assertEquals(36, Band.GHZ5.channel(5180))
        assertEquals(Band.GHZ6, Band.of(5955)); assertEquals(5, Band.GHZ6.channel(5975)); assertNull(Band.of(60000))
        for (b in Band.entries) for (c in b.candidates) assertEquals(c, b.channel(b.frequency(c)))
    }

    @Test fun `recomienda el canal menos cargado`() {
        val nets = listOf(net("A", -40, 1), net("B", -45, 6), net("C", -85, 11), net("Mía", -30, 1))
        val r = Wifi.advise(nets, Band.GHZ2, "Mía", 2412)
        assertEquals(11, r.best); assertEquals(1, r.current); assertTrue(r.change)
        assertEquals("Mejor el canal 11 que el tuyo, el 1. El 11 lo pisa 1 red; el tuyo lo pisa 1 red.", r.text)
        assertFalse(Wifi.advise(nets, Band.GHZ2, "Mía", 2462).change)
        assertFalse(Wifi.advise(listOf(net("Mía", -30, 6)), Band.GHZ2, "Mía", 2437).change) // sola en la banda: nada que ganar
        assertNull(Wifi.advise(nets, Band.GHZ5, "Mía", 2412).current)
        assertEquals("Mejor el canal 6 que el tuyo, el 1. El 6 no lo usa ninguna otra red; el tuyo lo pisa 1 red.", Wifi.advise(listOf(net("A", -40, 1)), Band.GHZ2, "Mía", 2412).text)
    }

    @Test fun `una red ancha ocupa varios canales`() {
        val wide = net("A", -50, 36, Band.GHZ5, 80, 5210)
        for (c in listOf(36, 40, 44, 48)) assertEquals(1.0, Wifi.overlap(wide, Band.GHZ5.frequency(c)), 0.0)
        assertEquals(0.0, Wifi.overlap(wide, Band.GHZ5.frequency(52)), 0.0); assertEquals(149, Wifi.advise(listOf(wide), Band.GHZ5, null, null).best)
        val low = net("B", -80, 48, Band.GHZ5)
        assertTrue(Wifi.advise(listOf(net("A", -40, 36, Band.GHZ5), wide, low), Band.GHZ5, "Mía", 5180).text.endsWith("Si el tuyo tampoco, usa el 40."))
        assertFalse("149" in Wifi.advise(listOf(low), Band.GHZ5, "Mía", 5180).text)
        assertEquals(0.25, Wifi.overlap(net("B", -50, 3), Band.GHZ2.frequency(6)), 0.001)
    }

    @Test fun `seguridad de las redes`() {
        assertEquals("WPA2" to false, Wifi.security("[WPA2-PSK-CCMP][RSN-PSK-CCMP][ESS]")); assertEquals("WPA2/WPA3" to false, Wifi.security("[RSN-PSK+SAE-CCMP][ESS]"))
        assertEquals("WPA3" to false, Wifi.security("[RSN-SAE-CCMP][ESS]")); assertEquals("WPA/WPA2" to false, Wifi.security("[WPA-PSK-TKIP][WPA2-PSK-CCMP][ESS]"))
        assertEquals("WPA, antigua" to true, Wifi.security("[WPA-PSK-TKIP][ESS]")); assertEquals("Abierta" to true, Wifi.security("[ESS]")); assertEquals("WEP, insegura" to true, Wifi.security("[WEP][ESS]"))
        assertEquals("WPA Empresa" to false, Wifi.security("[RSN-EAP/SHA1-CCMP][ESS]")); assertEquals("Abierta con cifrado" to false, Wifi.security("[RSN-OWE-CCMP][ESS]"))
    }

    @Test fun `la evolución de la señal no repite ni guarda de más`() {
        val h = SignalHistory(1000); h.add("a", 1, -50); h.add("a", 1, -60); h.add("a", 900, -55); h.add("a", 1500, -52)
        assertEquals(listOf(900L to -55, 1500L to -52), h.of("a")); assertTrue(h.of("b").isEmpty())
    }

    @Test fun `solo busca en la red propia`() {
        val (list, whole) = Lan.addresses("192.168.1.34", 24)
        assertEquals(254, list.size); assertEquals("192.168.1.1", list.first()); assertEquals("192.168.1.254", list.last()); assertTrue(whole)
        assertEquals(1022, Lan.addresses("172.16.5.9", 22).first.size)
        val (near, all) = Lan.addresses("10.4.7.9", 8); assertEquals(254, near.size); assertEquals("10.4.7.1", near.first()); assertFalse(all)
        assertTrue(Lan.addresses("8.8.8.8", 24).first.isEmpty()); assertFalse(Lan.isPrivate("172.32.0.1")); assertFalse(Lan.isPrivate("192.169.0.1")); assertTrue(Lan.isPrivate("172.31.0.1"))
    }

    @Test fun `lee los nombres de los equipos`() {
        val q = Lan.nameQuery("192.168.1.34", 7)
        assertTrue(String(q, Charsets.ISO_8859_1).contains("\u000234\u00011\u0003168\u0003192\u0007in-addr\u0004arpa"))
        val name = byteArrayOf(5) + "Salon".toByteArray() + byteArrayOf(5) + "local".toByteArray() + byteArrayOf(0)
        val answer = q.copyOf().also { it[7] = 1 } + byteArrayOf(0xC0.toByte(), 12, 0, 12, 0, 1, 0, 0, 0, 9, 0, name.size.toByte()) + name
        assertEquals("Salon.local", Lan.parseName(answer, answer.size)); assertEquals("Salon", Lan.short("Salon.local."))
        assertNull(Lan.parseName(answer, answer.size - 4)); assertNull(Lan.parseName(ByteArray(3), 3)); assertNull(Lan.parseName(q, q.size))
        val loop = ByteArray(12).also { it[7] = 1 } + byteArrayOf(0xC0.toByte(), 12, 0, 12); assertNull(Lan.parseName(loop, loop.size))
        assertEquals("", Lan.short("192-168-1-34.lan")); assertFalse(Lan.lasting("Android_3f9a0c12bd")); assertTrue(Lan.lasting("iPhone-de-Ana")); assertEquals(32 + 18, Lan.netbiosQuery().size)
        val host = ByteArray(56) + byteArrayOf(1) + "PC-SALON       ".toByteArray() + byteArrayOf(0, 4, 0) + byteArrayOf(2, 0x11, 0x22, 0x33, 0x44, 0x55)
        assertEquals("PC-SALON" to "02:11:22:33:44:55", Lan.parseNetbios(host, host.size)); assertNull(Lan.parseNetbios(host, 70)); assertTrue(Lan.privateMac("02:11")); assertFalse(Lan.privateMac("00:11"))
        assertEquals("http://1/x", Lan.header("HTTP/1.1 200 OK\r\nLocation: http://1/x\r\nUSN: uuid:9\r\n", "LOCATION")); assertEquals("Tele & más", Lan.tag("<a><friendlyName>Tele &amp; más</friendlyName></a>", "friendlyName"))
    }

    @Test fun `avisa solo de los equipos que sabe que son nuevos`() {
        fun f(ip: String, vararg ids: String, router: Boolean = false) = Found(ip, ids.firstOrNull().orEmpty(), "", ids.toSet(), router)
        val (first, saved) = Lan.compare(null, listOf(f("10.0.0.1", router = true), f("10.0.0.2", "tele"), f("10.0.0.3")), 1000)
        assertTrue(first.all { it.presence == Presence.HERE }); assertEquals(2, saved.size); assertFalse(first.single { it.ip == "10.0.0.3" }.identified)
        // La tele cambia de dirección y otro equipo ocupa la suya.
        val (next, kept) = Lan.compare(saved, listOf(f("10.0.0.1", "otro router", router = true), f("10.0.0.9", "uuid", "tele"), f("10.0.0.2", "móvil"), f("10.0.0.4")), 2000)
        assertEquals(listOf("10.0.0.2"), next.filter { it.presence == Presence.NEW }.map { it.ip })
        val (again, _) = Lan.compare(kept, listOf(f("10.0.0.9", "uuid")), 3000)
        assertEquals(Presence.HERE, again.single { it.ip == "10.0.0.9" }.presence); assertEquals(2, again.count { it.presence == Presence.AWAY })
        assertTrue(Lan.compare(kept, emptyList(), 40L * 24 * 3600 * 1000).first.isEmpty())
        assertEquals(Presence.NEW, Lan.compare(kept, listOf(f("10.0.0.2", "móvil")), 3000).first.first().presence) // sigue siendo nuevo hasta que se marca
    }

    @Test fun `la lista de equipos se guarda por red`() {
        val s = LanStore(File(root, "d.json")); assertNull(s.read("a"))
        s.write("a", listOf(Neighbor("10.0.0.2", "Tele", "LG", setOf("x", "y"), 5, true))); s.write("b", emptyList())
        val n = s.read("a")!!.single(); assertEquals(setOf("x", "y"), n.ids); assertTrue(n.known); assertEquals("LG", n.maker)
        s.forget("a"); assertNull(s.read("a")); assertEquals(0, s.read("b")!!.size)
    }

    private fun judge(vararg parts: Pair<Int, Beat>, mobile: Boolean = false, cable: Boolean = false) = Stability.judge(parts.flatMap { (n, b) -> List(n) { b } }, mobile, cable)

    @Test fun `dice dónde falla la conexión`() {
        val ok = Beat(5.0, 20.0)
        assertNull(judge(19 to ok)); assertEquals("Conexión estable", judge(60 to ok)!!.title)
        assertEquals("Conexión estable", judge(60 to Beat(90.0, 20.0))!!.title) // muchos routers dejan los ping para el final
        assertEquals("Falla tu operador", judge(50 to ok, 5 to Beat(5.0, null), 5 to ok)!!.title); assertEquals("Tu operador va justo", judge(60 to Beat(5.0, 100.0))!!.title)
        assertEquals("No se sabe dónde falla", judge(60 to Beat(null, 300.0))!!.title)
        assertEquals("Sin conexión", judge(60 to Beat(null, null))!!.title); assertEquals("Fallan tus datos móviles", judge(60 to Beat(null, null), mobile = true)!!.title)
        assertEquals("Falla tu wifi", judge(50 to ok, 5 to Beat(null, null), 5 to ok)!!.title); assertEquals("Tu wifi va justo", judge(60 to Beat(40.0, 100.0))!!.title)
        assertEquals("Fallan tu wifi y tu operador", judge(40 to ok, 5 to Beat(null, null), 5 to ok, 5 to Beat(5.0, null), 5 to ok)!!.title)
        assertEquals("Falla tu cable o tu router", judge(50 to ok, 5 to Beat(null, null), 5 to ok, cable = true)!!.title)
        assertEquals("Fallan tus datos móviles", judge(60 to Beat(null, 300.0), mobile = true)!!.title)
        val v = judge(50 to ok, 3 to Beat(5.0, null), 7 to ok)!!; assertEquals(1, v.internet.cuts); assertEquals(5.0, v.internet.loss, 0.01); assertEquals(20.0, v.internet.latency!!, 0.0)
    }

    @Test fun `lee las MAC y reconoce los equipos por ellas`() {
        val table = Lan.parseArp("""
            10.0.0.1 dev wlan0 lladdr 1c:3b:f3:00:00:01 router REACHABLE
            10.0.0.2 dev wlan0 lladdr 92:11:22:33:44:55 STALE
            10.0.0.3 dev wlan0  FAILED
            10.0.0.4 dev wlan0 lladdr 1c:3b:f3:00:00:04 REACHABLE
            10.0.0.5 dev wlan0 lladdr 1c:3b:f3:00:00:05 STALE
            10.0.0.6 dev rmnet0 lladdr 1c:3b:f3:00:00:06 REACHABLE
            sin permiso""", "wlan0")
        assertEquals(listOf("10.0.0.1", "10.0.0.2", "10.0.0.4", "10.0.0.5"), table.map { it.ip }); assertEquals("1C:3B:F3:00:00:01", table[0].mac)
        val makers = Lan.makers(sequenceOf("Otro\tAABBCC", "TP-Link\t0000001C3BF3"), table.map { it.mac }); assertEquals(setOf("TP-Link"), makers.values.toSet()); assertEquals(3, makers.size)
        fun f(ip: String, vararg ids: String) = Found(ip, "", "", ids.toSet(), ip == "10.0.0.1")
        val plain = listOf(f("10.0.0.1"), f("10.0.0.2"), f("10.0.0.3")); val near = (1..9).map { "10.0.0.$it" }
        val found = Lan.withMacs(plain, table, near, makers)
        assertEquals(listOf("10.0.0.1", "10.0.0.2", "10.0.0.3", "10.0.0.4"), found.map { it.ip }) // el 4 contesta al sistema aunque no a Netto; el 5 puede haberse ido
        assertEquals(listOf("TP-Link", "Dirección privada", "", "TP-Link"), found.map { it.maker }); assertEquals("", found[2].mac)
        // Activar las MAC no convierte en nuevo lo que ya estaba sin identificar.
        val (_, before) = Lan.compare(null, plain, 1000)
        val (shown, kept) = Lan.compare(before, found, 2000, true); assertTrue(shown.none { it.presence == Presence.NEW }); assertEquals("92:11:22:33:44:55", shown.first { it.ip == "10.0.0.2" }.mac)
        val other = Found("10.0.0.7", "", "", setOf("arp:1C:3B:F3:00:00:07"), mac = "1C:3B:F3:00:00:07")
        assertEquals(listOf("10.0.0.7"), Lan.compare(kept, found + other, 3000, true).first.filter { it.presence == Presence.NEW }.map { it.ip })
        // Sin leerlas, no se da por desconectado a quien solo se conoce por su MAC, y no se olvida.
        val (hidden, still) = Lan.compare(kept, plain, 3000); assertTrue(hidden.none { it.presence == Presence.AWAY }); assertEquals(kept.size, still.size)
        // Detrás de un repetidor todos llevan su MAC: no los distingue.
        val same = Lan.parseArp("10.0.0.2 dev w lladdr 1c:3b:f3:00:00:04 STALE\n10.0.0.3 dev w lladdr 1c:3b:f3:00:00:04 STALE", "w")
        assertTrue(Lan.withMacs(plain, same, near, makers).all { it.ids.isEmpty() })
    }

    @Test fun `resume la cobertura`() {
        val salon = Spot("Salón", -50, "5 GHz", 0); val pasillo = Spot("Pasillo", -70, "5 GHz", 0); val bano = Spot("Baño", -82, "5 GHz", 0)
        assertEquals("La señal llega bien a todos los sitios medidos.", Coverage.summary(listOf(salon, salon)))
        assertEquals("Llega mal a: Baño. Allí prueba la red de 2,4 GHz, que llega más lejos. Cambia el router de sitio o pon un repetidor donde aún llegue, por ejemplo en Pasillo.", Coverage.summary(listOf(salon, bano, pasillo)))
        assertEquals(-60, Coverage.median(listOf(-50, -60, -90)))
    }
}
