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
}
