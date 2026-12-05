package dev.kopche.deck

import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.File

/** Every language is complete (docs/ux.md §9): every English text exists in it, with the same placeholders. */
class StringsTest {
    private val languages = listOf("bg", "ru")

    private fun strings(dir: String): Map<String, String> {
        val xml = File("src/main/res/$dir/strings.xml").readText()
        return Regex("""<string name="([^"]+)"[^>]*>(.*?)</string>""", RegexOption.DOT_MATCHES_ALL)
            .findAll(xml).filterNot { "translatable=\"false\"" in it.value } // internal ids, not shown to people
            .associate { it.groupValues[1] to it.groupValues[2] }
    }

    @Test
    fun every_language_has_every_english_text_and_nothing_extra() {
        val en = strings("values")
        for (lang in languages) {
            val other = strings("values-$lang")
            assertEquals("missing in values-$lang", emptySet<String>(), en.keys - other.keys)
            assertEquals("only in values-$lang", emptySet<String>(), other.keys - en.keys)
        }
    }

    @Test
    fun placeholders_match() {
        val en = strings("values")
        val ph = Regex("""%\d+\$[sd]""")
        for (lang in languages) {
            val other = strings("values-$lang")
            val wrong = en.keys.filter { k -> other[k] != null && ph.findAll(en[k]!!).map { it.value }.toSet() != ph.findAll(other[k]!!).map { it.value }.toSet() }
            assertEquals("placeholders differ in values-$lang", emptyList<String>(), wrong)
        }
    }

    @Test
    fun every_language_is_offered_in_android_settings() {
        val config = File("src/main/res/xml/locales_config.xml").readText()
        for (lang in listOf("en") + languages) assertEquals("$lang in locales_config", true, "android:name=\"$lang\"" in config)
    }
}
