package io.github.mattcarneiiro.shieldbreaker

import android.os.Bundle
import java.util.UUID

internal data class DeckPage(val id: String, val name: String)
internal data class DeckButton(val name: String, val action: RemoteAction)

/** Read-only page items. They display local or already synchronized state and never send requests. */
internal enum class DeckWidget(val id: String) {
    CLOCK("clock"), CONNECTION("connection"), UPTIME("uptime"), PCLOAD("pcload")
}

internal class DeckPages(saved: Bundle?, homeName: String) {
    val home = DeckPage("home", homeName)
    private val entries = mutableListOf(home)
    private val buttonsByPage = mutableMapOf<String, MutableList<DeckButton>>()
    val buttons: List<DeckButton> get() = buttonsOn(selected)
    private val widgetsByPage = mutableMapOf<String, MutableList<DeckWidget>>()
    val widgets: List<DeckWidget> get() = widgetsOn(selected)
    val availableWidgets: List<DeckWidget>
        get() = if (selected == home) emptyList() else DeckWidget.entries - widgets.toSet()
    val pages: List<DeckPage> get() = entries
    var selected = home
        private set

    init {
        val ids = saved?.getStringArrayList("ids").orEmpty()
        val names = saved?.getStringArrayList("names").orEmpty()
        for ((id, name) in ids.zip(names)) {
            if (entries.any { it.id == id } || !free(name)) continue
            entries.add(DeckPage(id, name))
            for (widgetId in saved?.getBundle("widgets")?.getStringArrayList(id).orEmpty()) {
                val widget = DeckWidget.entries.find { it.id == widgetId } ?: continue
                val list = widgetsByPage.getOrPut(id) { mutableListOf() }
                if (widget !in list) list.add(widget)
            }
            val config = saved?.getBundle("buttons")?.getBundle(id) ?: continue
            val labels = config.getStringArrayList("labels").orEmpty()
            val actions = config.getStringArrayList("actions").orEmpty()
            for ((label, actionId) in labels.zip(actions)) {
                val action = RemoteAction.entries.find { it.id == actionId } ?: continue
                val list = buttonsByPage.getOrPut(id) { mutableListOf() }
                if (validButton(list, label.trim())) list.add(DeckButton(label.trim(), action))
            }
        }
        selected = entries.find { it.id == saved?.getString("selected") } ?: home
    }

    private fun valid(name: String, except: DeckPage? = null) =
        name.isNotBlank() && entries.none { it != except && it.name.equals(name, ignoreCase = true) }

    // The name of Home follows the language of the tablet, so it must not reject a page that already exists.
    private fun free(name: String) = name.isNotBlank() && entries.none { it != home && it.name.equals(name, ignoreCase = true) }

    fun buttonsOn(page: DeckPage): List<DeckButton> = buttonsByPage[page.id].orEmpty()

    fun widgetsOn(page: DeckPage): List<DeckWidget> = widgetsByPage[page.id].orEmpty()

    fun select(page: DeckPage) { selected = entries.first { it.id == page.id } }

    fun create(input: String): Boolean = valid(input.trim()) && add(input.trim())

    /** A page from a layout file. It was made under any language, so it may have the name of Home in this one. */
    fun restore(input: String): Boolean = free(input.trim()) && add(input.trim())

    private fun add(name: String): Boolean {
        selected = DeckPage(UUID.randomUUID().toString(), name)
        entries.add(selected)
        return true
    }

    fun rename(input: String): Boolean {
        val name = input.trim()
        if (selected == home || name != selected.name && !valid(name, selected)) return false
        val index = entries.indexOf(selected)
        selected = selected.copy(name = name)
        entries[index] = selected
        return true
    }

    fun deleteSelected() {
        buttonsByPage.remove(selected.id)
        widgetsByPage.remove(selected.id)
        if (selected != home) entries.remove(selected)
        selected = home
    }

    /** Adds a button when [index] is null. Names are trimmed, nonblank, short and unique on the page. */
    fun saveButton(index: Int?, input: String, action: RemoteAction): Boolean {
        if (selected == home) return false
        val list = buttonsByPage.getOrPut(selected.id) { mutableListOf() }
        val name = input.trim()
        if (index != null && index !in list.indices) return false
        if (!validButton(list, name, index)) return false
        val button = DeckButton(name, action)
        if (index == null) list.add(button) else list[index] = button
        return true
    }

    private fun validButton(list: List<DeckButton>, name: String, except: Int? = null) =
        name.isNotEmpty() && name.length <= MAX_BUTTON_NAME &&
            list.withIndex().none { (i, b) -> i != except && b.name.equals(name, ignoreCase = true) }

    fun removeButton(index: Int) {
        val list = buttonsByPage[selected.id] ?: return
        if (index in list.indices) list.removeAt(index)
    }

    /** Each widget type appears at most once per custom page. */
    fun addWidget(widget: DeckWidget): Boolean {
        if (widget !in availableWidgets) return false
        widgetsByPage.getOrPut(selected.id) { mutableListOf() }.add(widget)
        return true
    }

    fun removeWidget(widget: DeckWidget) {
        widgetsByPage[selected.id]?.remove(widget)
    }

    fun save() = Bundle().apply {
        val custom = entries.drop(1)
        putStringArrayList("ids", ArrayList(custom.map { it.id }))
        putStringArrayList("names", ArrayList(custom.map { it.name }))
        putString("selected", selected.id)
        putBundle("widgets", Bundle().apply {
            for ((id, list) in widgetsByPage) putStringArrayList(id, ArrayList(list.map { it.id }))
        })
        putBundle("buttons", Bundle().apply {
            for ((id, list) in buttonsByPage) putBundle(id, Bundle().apply {
                putStringArrayList("labels", ArrayList(list.map { it.name }))
                putStringArrayList("actions", ArrayList(list.map { it.action.id }))
            })
        })
    }

    companion object {
        const val MAX_BUTTON_NAME = 24
        const val MAX_PAGE_NAME = 64
    }
}
