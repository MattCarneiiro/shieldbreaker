package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.os.Bundle
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/** A single private settings record keeps page contents, selection and theme in sync. */
internal class DeckLayoutStore(context: Context) {
    private val preferences = context.getSharedPreferences("deck_layout", Context.MODE_PRIVATE)

    data class Layout(val pages: Bundle, val theme: DeckTheme)

    fun load(): Layout? {
        val text = preferences.all[LAYOUT_KEY] as? String ?: return null
        val record = try {
            JSONObject(text)
        } catch (_: JSONException) {
            return null
        }
        if (record.opt("version") != VERSION) return null
        val savedPages = record.optJSONArray("pages") ?: return null
        val ids = arrayListOf<String>()
        val names = arrayListOf<String>()
        val buttons = Bundle()
        val widgets = Bundle()
        for (index in 0 until savedPages.length()) {
            val page = savedPages.optJSONObject(index) ?: continue
            val id = page.opt("id") as? String ?: continue
            val name = page.opt("name") as? String ?: continue
            if (id.isBlank() || id == "home" || id in ids || name.isBlank()) continue
            ids.add(id)
            names.add(name)
            val widgetIds = page.optJSONArray("widgets") ?: JSONArray()
            widgets.putStringArrayList(id, ArrayList((0 until widgetIds.length())
                .mapNotNull { widgetIds.opt(it) as? String }))
            val entries = page.optJSONArray("buttons") ?: JSONArray()
            buttons.putBundle(id, Bundle().apply {
                val labels = arrayListOf<String>()
                val actions = arrayListOf<String>()
                for (i in 0 until entries.length()) {
                    val button = entries.optJSONObject(i) ?: continue
                    val label = button.opt("label") as? String ?: continue
                    val action = button.opt("action") as? String ?: continue
                    labels.add(label)
                    actions.add(action)
                }
                putStringArrayList("labels", labels)
                putStringArrayList("actions", actions)
            })
        }
        val pages = Bundle().apply {
            putStringArrayList("ids", ids)
            putStringArrayList("names", names)
            putString("selected", record.opt("selectedPage") as? String)
            putBundle("buttons", buttons)
            putBundle("widgets", widgets)
        }
        return Layout(pages, DeckTheme.restore(record.opt("theme") as? String))
    }

    fun save(pages: DeckPages, theme: DeckTheme) {
        val custom = JSONArray()
        for (page in pages.pages.drop(1)) {
            val buttons = JSONArray()
            for (button in pages.buttonsOn(page)) {
                buttons.put(JSONObject().put("label", button.name).put("action", button.action.id))
            }
            custom.put(JSONObject()
                .put("id", page.id)
                .put("name", page.name)
                .put("buttons", buttons)
                .put("widgets", JSONArray(pages.widgetsOn(page).map { it.id })))
        }
        val record = JSONObject()
            .put("version", VERSION)
            .put("selectedPage", pages.selected.id)
            .put("theme", theme.id)
            .put("pages", custom)
        preferences.edit().putString(LAYOUT_KEY, record.toString()).apply()
    }

    private companion object {
        const val LAYOUT_KEY = "layout"
        const val VERSION = 1
    }
}
