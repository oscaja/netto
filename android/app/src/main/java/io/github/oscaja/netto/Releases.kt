// Aviso de versiones nuevas. Las de Android llevan etiquetas android-vX.Y.Z para no mezclarse con las de Windows.
package io.github.oscaja.netto

import java.net.HttpURLConnection
import java.net.URL
import org.json.JSONArray

class Release(val version: String, val notes: String, val page: String)

object Releases {
    private const val URL_LIST = "https://api.github.com/repos/oscaja/netto/releases?per_page=50"
    private const val PAGE = "https://github.com/oscaja/netto/releases/tag/"
    private val tag = Regex("""android-v(\d{1,5}\.\d{1,5}\.\d{1,5})""")

    /** La versión de Android más alta que esté publicada, o null si no hay ninguna. */
    fun parse(json: String): Release? {
        val list = JSONArray(json)
        return (0 until list.length()).map { list.getJSONObject(it) }.filter { !it.optBoolean("draft") && !it.optBoolean("prerelease") }.mapNotNull { o ->
            val name = o.optString("tag_name")
            tag.matchEntire(name)?.let { Release(it.groupValues[1], o.optString("body").trim(), PAGE + name) }
        }.maxWithOrNull { a, b -> compare(a.version, b.version) }
    }

    fun compare(a: String, b: String): Int {
        val x = a.split("."); val y = b.split(".")
        for (i in 0 until maxOf(x.size, y.size)) {
            val d = (x.getOrNull(i)?.toIntOrNull() ?: 0).compareTo(y.getOrNull(i)?.toIntOrNull() ?: 0)
            if (d != 0) return d
        }
        return 0
    }

    fun latest(): Release? {
        val c = URL(URL_LIST).openConnection() as HttpURLConnection
        c.connectTimeout = 10000; c.readTimeout = 10000
        c.setRequestProperty("User-Agent", "Netto")
        try { return parse(c.inputStream.bufferedReader().use { it.readText() }) } finally { c.disconnect() }
    }
}
