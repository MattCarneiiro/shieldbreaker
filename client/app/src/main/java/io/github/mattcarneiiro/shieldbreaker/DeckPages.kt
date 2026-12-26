package io.github.mattcarneiiro.shieldbreaker

import android.os.Bundle
import java.util.UUID

internal data class DeckPage(val id: String, val name: String)

internal class DeckPages(saved: Bundle?, homeName: String) {
    val home = DeckPage("home", homeName)
    private val entries = mutableListOf(home)
    val pages: List<DeckPage> get() = entries
    var selected = home
        private set

    init {
        val ids = saved?.getStringArrayList("ids").orEmpty()
        val names = saved?.getStringArrayList("names").orEmpty()
        for ((id, name) in ids.zip(names)) {
            if (entries.none { it.id == id } && valid(name)) entries.add(DeckPage(id, name))
        }
        selected = entries.find { it.id == saved?.getString("selected") } ?: home
    }

    private fun valid(name: String, except: DeckPage? = null) =
        name.isNotBlank() && entries.none { it != except && it.name.equals(name, ignoreCase = true) }

    fun select(page: DeckPage) { selected = entries.first { it.id == page.id } }

    fun create(input: String): Boolean {
        val name = input.trim()
        if (!valid(name)) return false
        selected = DeckPage(UUID.randomUUID().toString(), name)
        entries.add(selected)
        return true
    }

    fun rename(input: String): Boolean {
        val name = input.trim()
        if (selected == home || !valid(name, selected)) return false
        val index = entries.indexOf(selected)
        selected = selected.copy(name = name)
        entries[index] = selected
        return true
    }

    fun deleteSelected() {
        if (selected != home) entries.remove(selected)
        selected = home
    }

    fun save() = Bundle().apply {
        val custom = entries.drop(1)
        putStringArrayList("ids", ArrayList(custom.map { it.id }))
        putStringArrayList("names", ArrayList(custom.map { it.name }))
        putString("selected", selected.id)
    }
}
