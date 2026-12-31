package io.github.mattcarneiiro.shieldbreaker

/** The groups of the catalogue and of the Control screen. */
internal enum class ActionGroup(val title: Int, val hint: Int) {
    MEDIA(R.string.group_media, 0),
    APPS(R.string.group_apps, 0),
    PC(R.string.pc_keys_group, 0),
    TARGETS(R.string.group_targets, R.string.group_targets_hint),
    SCRIPTS(R.string.group_scripts, R.string.group_scripts_hint),
    MACROS(R.string.group_macros, R.string.group_macros_hint)
}

/** How one action looks on every screen: its group, its icon and its short name. */
internal class ActionLook(val group: ActionGroup, val icon: Int, val label: Int) {
    companion object {
        /** The PC counter is a check of the connection, so it isn't offered. Pages that already have it still show it. */
        val catalogue: Map<ActionGroup, List<RemoteAction>> by lazy {
            RemoteAction.entries.filter { !it.reportsCounter }.groupBy { of(it).group }
        }

        fun of(action: RemoteAction): ActionLook = when (action) {
            RemoteAction.INCREMENT -> ActionLook(ActionGroup.APPS, R.drawable.glyph_counter, R.string.increment_pc)
            RemoteAction.RESET -> ActionLook(ActionGroup.APPS, R.drawable.glyph_refresh, R.string.reset_pc_counter)
            RemoteAction.SELECT_ALL -> ActionLook(ActionGroup.APPS, R.drawable.glyph_page, R.string.look_select_all)
            RemoteAction.FIND -> ActionLook(ActionGroup.APPS, R.drawable.glyph_find, R.string.look_find)
            RemoteAction.OPEN_NOTEPAD -> ActionLook(ActionGroup.APPS, R.drawable.glyph_note, R.string.app_notepad)
            RemoteAction.OPEN_CALCULATOR -> ActionLook(ActionGroup.APPS, R.drawable.glyph_calc, R.string.app_calculator)
            RemoteAction.MEDIA_PLAY_PAUSE -> ActionLook(ActionGroup.MEDIA, R.drawable.glyph_play, R.string.look_play)
            RemoteAction.MEDIA_NEXT -> ActionLook(ActionGroup.MEDIA, R.drawable.glyph_next, R.string.look_next)
            RemoteAction.MEDIA_PREVIOUS -> ActionLook(ActionGroup.MEDIA, R.drawable.glyph_previous, R.string.look_previous)
            RemoteAction.MEDIA_MUTE -> ActionLook(ActionGroup.MEDIA, R.drawable.glyph_mute, R.string.look_mute)
            RemoteAction.MEDIA_VOLUME_UP -> ActionLook(ActionGroup.MEDIA, R.drawable.glyph_volume_up, R.string.look_volume_up)
            RemoteAction.MEDIA_VOLUME_DOWN -> ActionLook(ActionGroup.MEDIA, R.drawable.glyph_volume_down, R.string.look_volume_down)
            RemoteAction.PC_LOCK -> ActionLook(ActionGroup.PC, R.drawable.glyph_lock, R.string.pc_lock_short)
            RemoteAction.PC_SCREEN_OFF -> ActionLook(ActionGroup.PC, R.drawable.glyph_screenoff, R.string.pc_screenoff_short)
            RemoteAction.PC_DESKTOP -> ActionLook(ActionGroup.PC, R.drawable.glyph_desktop, R.string.pc_desktop_short)
            RemoteAction.PC_TASK_VIEW -> ActionLook(ActionGroup.PC, R.drawable.glyph_taskview, R.string.pc_taskview_short)
            RemoteAction.PC_SCREENSHOT -> ActionLook(ActionGroup.PC, R.drawable.glyph_screenshot, R.string.pc_screenshot_short)
            RemoteAction.PC_SLEEP -> ActionLook(ActionGroup.PC, R.drawable.glyph_sleep, R.string.pc_sleep_short)
            RemoteAction.OPEN_TARGET_1 -> target(R.string.look_target_1)
            RemoteAction.OPEN_TARGET_2 -> target(R.string.look_target_2)
            RemoteAction.OPEN_TARGET_3 -> target(R.string.look_target_3)
            RemoteAction.OPEN_TARGET_4 -> target(R.string.look_target_4)
            RemoteAction.RUN_SCRIPT_1 -> script(R.string.look_script_1)
            RemoteAction.RUN_SCRIPT_2 -> script(R.string.look_script_2)
            RemoteAction.RUN_SCRIPT_3 -> script(R.string.look_script_3)
            RemoteAction.RUN_SCRIPT_4 -> script(R.string.look_script_4)
            RemoteAction.RUN_MACRO_1 -> macro(R.string.look_macro_1)
            RemoteAction.RUN_MACRO_2 -> macro(R.string.look_macro_2)
            RemoteAction.RUN_MACRO_3 -> macro(R.string.look_macro_3)
            RemoteAction.RUN_MACRO_4 -> macro(R.string.look_macro_4)
        }

        private fun target(label: Int) = ActionLook(ActionGroup.TARGETS, R.drawable.glyph_folder, label)
        private fun script(label: Int) = ActionLook(ActionGroup.SCRIPTS, R.drawable.glyph_script, label)
        private fun macro(label: Int) = ActionLook(ActionGroup.MACROS, R.drawable.glyph_macro, label)
    }
}
