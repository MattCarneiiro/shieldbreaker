package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Bundle
import android.os.Looper
import android.view.View
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.RadioButton
import android.widget.RadioGroup
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24])
class DeckButtonTest {
    @Test fun buttonsBelongToTheirPageAndSurviveRecreation() {
        val pages = DeckPages(Bundle(), "Home")
        assertFalse(pages.saveButton(null, "Run", RemoteAction.RESET))
        pages.create("Work")
        val work = pages.selected
        assertFalse(pages.saveButton(null, " ", RemoteAction.INCREMENT))
        pages.saveButton(null, "Count", RemoteAction.INCREMENT)
        pages.saveButton(0, " Clear ", RemoteAction.RESET)
        pages.rename("Desk")
        pages.create("Play")
        assertTrue(pages.buttons.isEmpty())
        pages.select(work)
        val restored = DeckPages(pages.save(), "Home")
        assertEquals(listOf(DeckButton("Clear", RemoteAction.RESET)), restored.buttons)
        restored.removeButton(0)
        assertTrue(restored.buttons.isEmpty())
        restored.saveButton(null, "Temp", RemoteAction.INCREMENT)
        restored.deleteSelected()
        restored.create("Desk")
        assertTrue(restored.buttons.isEmpty())
    }

    @Test fun namesAreShortAndUniqueOnTheirPage() {
        val pages = DeckPages(null, "Home")
        pages.create("Work")
        val limit = "x".repeat(DeckPages.MAX_BUTTON_NAME)
        assertTrue(pages.saveButton(null, " $limit ", RemoteAction.INCREMENT))
        assertFalse(pages.saveButton(null, limit + "y", RemoteAction.INCREMENT))
        assertTrue(pages.saveButton(null, "Count", RemoteAction.INCREMENT))
        assertFalse(pages.saveButton(null, " COUNT ", RemoteAction.RESET))
        assertTrue(pages.saveButton(1, "count", RemoteAction.RESET))
        assertFalse(pages.saveButton(0, "Count", RemoteAction.RESET))
        assertFalse(pages.saveButton(5, "Other", RemoteAction.RESET))
        pages.removeButton(5)
        pages.create("Play")
        assertTrue(pages.saveButton(null, "Count", RemoteAction.INCREMENT))
        assertEquals(listOf(limit, "count"), DeckPages(pages.save().apply {
            putString("selected", pages.pages[1].id)
        }, "Home").buttons.map { it.name })
    }

    @Test fun editorKeepsFocusSendsNothingAndRestoresAfterRotation() {
        val saved = Bundle()
        fun dialog() = ShadowAlertDialog.getLatestAlertDialog()
        fun idle() = shadowOf(Looper.getMainLooper()).idle()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val panel = activity.findViewById<LinearLayout>(R.id.custom_controls)
            activity.findViewById<View>(R.id.pages).performClick()
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            idle()
            dialog().findViewById<EditText>(R.id.page_input).setText("Desk")
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()

            panel.findViewWithTag<View>("add_button").performClick()
            idle()
            val editor = dialog()
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            assertTrue(editor.isShowing)
            editor.findViewById<EditText>(R.id.button_input).setText("Count")
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            assertFalse(editor.isShowing)
            assertTrue(panel.findViewWithTag<View>("add_button").isFocused)
            val run = (panel.getChildAt(0) as LinearLayout).getChildAt(0) as Button
            assertEquals("Count", run.text)
            assertFalse("Offline buttons stay locked", run.isEnabled)
            assertFalse(activity.findViewById<View>(R.id.empty_page).isShown)

            panel.findViewWithTag<View>("edit_0").performClick()
            idle()
            dialog().findViewById<EditText>(R.id.button_input).setText("Clear")
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            assertTrue(panel.findViewWithTag<View>("edit_0").isFocused)
            controller.saveInstanceState(saved)
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val activity = controller.get()
            val panel = activity.findViewById<LinearLayout>(R.id.custom_controls)
            assertEquals("Desk", activity.findViewById<TextView>(R.id.deck_title).text)
            assertEquals("Clear", ((panel.getChildAt(0) as LinearLayout).getChildAt(0) as Button).text)
            panel.findViewWithTag<View>("edit_0").performClick()
            idle()
            dialog().getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
            idle()
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            idle()
            assertNull(panel.findViewWithTag<View>("edit_0"))
            assertTrue(panel.findViewWithTag<View>("add_button").isFocused)
            assertTrue(activity.findViewById<View>(R.id.empty_page).isShown)
        }
    }

    @Test fun bindingControlsNeverSubmitsAndOneTapQueuesOneAction() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val panel = RemotePanel(controller.get())
            val control = Button(controller.get())
            val queue = RemoteActions()
            panel.bindCustom(listOf(control to RemoteAction.INCREMENT))
            assertFalse(control.isEnabled)
            panel.attach(queue)
            panel.bindCustom(listOf(control to RemoteAction.RESET))
            assertNull(queue.processNext(0) { error("Editing sent an action") })
            control.performClick()
            assertFalse(control.isEnabled)
            control.performClick()
            val reply = queue.processNext(0) { request ->
                assertEquals(RemoteAction.RESET, request.action)
                ProbeReply(feedback = ActionFeedback(ActionStatus.EXECUTED, 0))
            }
            panel.complete(requireNotNull(reply))
            assertTrue(control.isEnabled)
            assertNull(queue.processNext(0) { error("Duplicate action") })
            panel.detach()
            assertFalse(control.isEnabled)
        }
    }

    @Test fun editorSavesShortcutAndPanelReportsDeliveryAndFailure() {
        val initial = Bundle().apply {
            putBundle("pages", DeckPages(null, "Home").apply { create("Desk") }.save())
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(initial).use { controller ->
            val activity = controller.get()
            val controls = activity.findViewById<LinearLayout>(R.id.custom_controls)
            controls.findViewWithTag<View>("add_button").performClick()
            val editor = ShadowAlertDialog.getLatestAlertDialog()
            val name = editor.findViewById<EditText>(R.id.button_input)
            val form = name.parent as LinearLayout
            val options = form.getChildAt(1) as RadioGroup
            assertEquals("Ctrl+A", (options.getChildAt(2) as RadioButton).text)
            val find = options.getChildAt(3) as RadioButton
            assertEquals("Ctrl+F", find.text)
            find.performClick()
            name.setText("Find")
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()

            val loaded = requireNotNull(DeckLayoutStore(activity).load())
            val config = DeckPages(loaded.pages, "Home").buttons.single()
            assertEquals(DeckButton("Find", RemoteAction.FIND), config)
            val button = (controls.getChildAt(0) as LinearLayout).getChildAt(0)
            assertFalse(button.isEnabled)

            val panel = RemotePanel(activity)
            val queue = RemoteActions()
            panel.attach(queue)
            panel.bindCustom(listOf(button to config.action))
            assertNull(queue.processNext(0) { error("Assigning a shortcut sent an action") })
            val result = activity.findViewById<TextView>(R.id.action_result)
            for ((status, title) in listOf(
                ActionStatus.FAILED to "Shortcut failed · Ctrl+F",
                ActionStatus.EXECUTED to "Sent · Ctrl+F"
            )) {
                button.performClick()
                assertFalse(button.isEnabled)
                val reply = queue.processNext(0) { request ->
                    assertEquals(RemoteAction.FIND, request.action)
                    ProbeReply(feedback = ActionFeedback(status))
                }
                panel.complete(requireNotNull(reply))
                assertTrue(result.text.startsWith(title))
                assertTrue(button.isEnabled)
                assertNull(queue.processNext(0) { error("Duplicate shortcut") })
            }
        }
    }

    @Test fun editorOffersFixedAppsAndShowsLaunchFeedback() {
        val initial = Bundle().apply {
            putBundle("pages", DeckPages(null, "Home").apply { create("Desk") }.save())
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(initial).use { controller ->
            val activity = controller.get()
            val controls = activity.findViewById<LinearLayout>(R.id.custom_controls)
            controls.findViewWithTag<View>("add_button").performClick()
            val editor = ShadowAlertDialog.getLatestAlertDialog()
            val name = editor.findViewById<EditText>(R.id.button_input)
            val options = (name.parent as LinearLayout).getChildAt(1) as RadioGroup
            val notepad = options.findViewWithTag<RadioButton>(RemoteAction.OPEN_NOTEPAD)
            val calculator = options.findViewWithTag<RadioButton>(RemoteAction.OPEN_CALCULATOR)
            assertEquals("Open Notepad", notepad.text)
            assertEquals("Open Calculator", calculator.text)
            calculator.performClick()
            name.setText("Calculator")
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            val saved = requireNotNull(DeckLayoutStore(activity).load())
            val config = DeckPages(saved.pages, "Home").buttons.single()
            assertEquals(DeckButton("Calculator", RemoteAction.OPEN_CALCULATOR), config)
            val button = (controls.getChildAt(0) as LinearLayout).getChildAt(0)
            assertFalse(button.isEnabled)

            val panel = RemotePanel(activity)
            val queue = RemoteActions()
            panel.attach(queue)
            panel.bindCustom(listOf(button to config.action))
            assertNull(queue.processNext(0) { error("Editing launched an application") })
            val result = activity.findViewById<TextView>(R.id.action_result)
            for ((status, title) in listOf(
                ActionStatus.DENIED to "Blocked · Calculator",
                ActionStatus.FAILED to "Could not open · Calculator",
                ActionStatus.EXECUTED to "Launch requested · Calculator"
            )) {
                button.performClick()
                assertFalse(button.isEnabled)
                panel.complete(requireNotNull(queue.processNext(0) { request ->
                    assertEquals(RemoteAction.OPEN_CALCULATOR, request.action)
                    ProbeReply(feedback = ActionFeedback(status))
                }))
                assertTrue(result.text.startsWith(title))
                assertTrue(button.isEnabled)
                assertNull(queue.processNext(0) { error("Duplicate launch") })
            }
        }
    }

    @Test fun editorOffersPcTargetSlotsAndExplainsHowToEnableThem() {
        val initial = Bundle().apply {
            putBundle("pages", DeckPages(null, "Home").apply { create("Files") }.save())
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(initial).use { controller ->
            val activity = controller.get()
            val controls = activity.findViewById<LinearLayout>(R.id.custom_controls)
            controls.findViewWithTag<View>("add_button").performClick()
            val editor = ShadowAlertDialog.getLatestAlertDialog()
            val name = editor.findViewById<EditText>(R.id.button_input)
            val options = (name.parent as LinearLayout).getChildAt(1) as RadioGroup
            for (slot in 1..4) {
                val action = RemoteAction.valueOf("OPEN_TARGET_$slot")
                assertEquals("Open PC target $slot", options.findViewWithTag<RadioButton>(action).text)
            }
            options.findViewWithTag<RadioButton>(RemoteAction.OPEN_TARGET_3).performClick()
            name.setText("Projects")
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            val saved = requireNotNull(DeckLayoutStore(activity).load())
            val config = DeckPages(saved.pages, "Home").buttons.single()
            assertEquals(DeckButton("Projects", RemoteAction.OPEN_TARGET_3), config)

            val button = (controls.getChildAt(0) as LinearLayout).getChildAt(0)
            val panel = RemotePanel(activity)
            val queue = RemoteActions()
            panel.attach(queue)
            panel.bindCustom(listOf(button to config.action))
            val result = activity.findViewById<TextView>(R.id.action_result)
            for ((status, title, detail) in listOf(
                Triple(ActionStatus.DENIED, "Blocked · PC target 3", "Configure this slot on the PC, then run action.allow open.slot3."),
                Triple(ActionStatus.FAILED, "Could not open · PC target 3", null),
                Triple(ActionStatus.EXECUTED, "Launch requested · PC target 3", null)
            )) {
                button.performClick()
                panel.complete(requireNotNull(queue.processNext(0) { request ->
                    assertEquals("open.slot3", request.action?.id)
                    ProbeReply(feedback = ActionFeedback(status))
                }))
                assertTrue(result.text.startsWith(title))
                detail?.let { assertTrue(result.text.toString().endsWith(it)) }
            }
        }
    }

    @Test fun editorOffersPcScriptSlotsAndReportsScriptOutcomes() {
        val initial = Bundle().apply {
            putBundle("pages", DeckPages(null, "Home").apply { create("Jobs") }.save())
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(initial).use { controller ->
            val activity = controller.get()
            val controls = activity.findViewById<LinearLayout>(R.id.custom_controls)
            controls.findViewWithTag<View>("add_button").performClick()
            val editor = ShadowAlertDialog.getLatestAlertDialog()
            val name = editor.findViewById<EditText>(R.id.button_input)
            val options = (name.parent as LinearLayout).getChildAt(1) as RadioGroup
            for (slot in 1..4) {
                val action = RemoteAction.valueOf("RUN_SCRIPT_$slot")
                assertEquals("Run PC script $slot", options.findViewWithTag<RadioButton>(action).text)
            }
            options.findViewWithTag<RadioButton>(RemoteAction.RUN_SCRIPT_2).performClick()
            name.setText("Backup")
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            val saved = requireNotNull(DeckLayoutStore(activity).load())
            val config = DeckPages(saved.pages, "Home").buttons.single()
            assertEquals(DeckButton("Backup", RemoteAction.RUN_SCRIPT_2), config)

            val button = (controls.getChildAt(0) as LinearLayout).getChildAt(0)
            val panel = RemotePanel(activity)
            val queue = RemoteActions()
            panel.attach(queue)
            panel.bindCustom(listOf(button to config.action))
            assertNull(queue.processNext(0) { error("Editing ran a script") })
            val result = activity.findViewById<TextView>(R.id.action_result)
            for ((status, title, detail) in listOf(
                Triple(ActionStatus.DENIED, "Blocked · PC script 2", "Pin this script on the PC, then run action.allow script.slot2."),
                Triple(ActionStatus.FAILED, "Could not run · PC script 2", "It may still be running or changed since it was pinned. Check the Host console."),
                Triple(ActionStatus.EXECUTED, "Script started · PC script 2", "The script runs on the PC. Its result stays in the Host console.")
            )) {
                button.performClick()
                assertFalse(button.isEnabled)
                panel.complete(requireNotNull(queue.processNext(0) { request ->
                    assertEquals("script.slot2", request.action?.id)
                    ProbeReply(feedback = ActionFeedback(status))
                }))
                assertTrue(result.text.startsWith(title))
                assertTrue(result.text.toString().endsWith(detail))
                assertTrue(button.isEnabled)
                assertNull(queue.processNext(0) { error("Duplicate script run") })
            }
        }
    }

    @Test fun editorOffersPcMediaKeysAndReportsMediaOutcomes() {
        val initial = Bundle().apply {
            putBundle("pages", DeckPages(null, "Home").apply { create("Media") }.save())
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(initial).use { controller ->
            val activity = controller.get()
            val controls = activity.findViewById<LinearLayout>(R.id.custom_controls)
            controls.findViewWithTag<View>("add_button").performClick()
            val editor = ShadowAlertDialog.getLatestAlertDialog()
            val name = editor.findViewById<EditText>(R.id.button_input)
            val options = (name.parent as LinearLayout).getChildAt(1) as RadioGroup
            for ((action, label) in listOf(
                RemoteAction.MEDIA_PLAY_PAUSE to "PC play/pause",
                RemoteAction.MEDIA_NEXT to "PC next track",
                RemoteAction.MEDIA_PREVIOUS to "PC previous track",
                RemoteAction.MEDIA_MUTE to "PC mute toggle",
                RemoteAction.MEDIA_VOLUME_UP to "PC volume up",
                RemoteAction.MEDIA_VOLUME_DOWN to "PC volume down"
            )) assertEquals(label, options.findViewWithTag<RadioButton>(action).text)
            options.findViewWithTag<RadioButton>(RemoteAction.MEDIA_VOLUME_UP).performClick()
            name.setText("Louder")
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            val saved = requireNotNull(DeckLayoutStore(activity).load())
            val config = DeckPages(saved.pages, "Home").buttons.single()
            assertEquals(DeckButton("Louder", RemoteAction.MEDIA_VOLUME_UP), config)

            val button = (controls.getChildAt(0) as LinearLayout).getChildAt(0)
            val panel = RemotePanel(activity)
            val queue = RemoteActions()
            panel.attach(queue)
            panel.bindCustom(listOf(button to config.action))
            assertNull(queue.processNext(0) { error("Editing sent a media key") })
            val result = activity.findViewById<TextView>(R.id.action_result)
            for ((status, title, detail) in listOf(
                Triple(ActionStatus.DENIED, "Blocked · PC volume up", activity.getString(R.string.pc_grant, "media.volumeup")),
                Triple(ActionStatus.FAILED, "Media key failed · PC volume up", activity.getString(R.string.pc_check)),
                Triple(ActionStatus.EXECUTED, "Sent · PC volume up", "Windows accepted the media key. Check the PC for the effect.")
            )) {
                button.performClick()
                assertFalse(button.isEnabled)
                button.performClick()
                panel.complete(requireNotNull(queue.processNext(0) { request ->
                    assertEquals("media.volumeup", request.action?.id)
                    ProbeReply(feedback = ActionFeedback(status))
                }))
                assertTrue(result.text.startsWith(title))
                assertTrue(result.text.toString().endsWith(detail))
                assertTrue(button.isEnabled)
                assertNull(queue.processNext(0) { error("Duplicate media key") })
            }
        }
    }

    @Test fun editorOffersPcMacroSlotsAndReportsMacroOutcomes() {
        val initial = Bundle().apply {
            putBundle("pages", DeckPages(null, "Home").apply { create("Flows") }.save())
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(initial).use { controller ->
            val activity = controller.get()
            val controls = activity.findViewById<LinearLayout>(R.id.custom_controls)
            controls.findViewWithTag<View>("add_button").performClick()
            val editor = ShadowAlertDialog.getLatestAlertDialog()
            val name = editor.findViewById<EditText>(R.id.button_input)
            val options = (name.parent as LinearLayout).getChildAt(1) as RadioGroup
            assertEquals(RemoteAction.entries.size, options.childCount)
            for (slot in 1..4) {
                val action = RemoteAction.valueOf("RUN_MACRO_$slot")
                assertEquals("Run PC macro $slot", options.findViewWithTag<RadioButton>(action).text)
            }
            options.findViewWithTag<RadioButton>(RemoteAction.RUN_MACRO_4).performClick()
            name.setText("Morning")
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            val saved = requireNotNull(DeckLayoutStore(activity).load())
            val config = DeckPages(saved.pages, "Home").buttons.single()
            assertEquals(DeckButton("Morning", RemoteAction.RUN_MACRO_4), config)

            val button = (controls.getChildAt(0) as LinearLayout).getChildAt(0)
            val panel = RemotePanel(activity)
            val queue = RemoteActions()
            panel.attach(queue)
            panel.bindCustom(listOf(button to config.action))
            assertNull(queue.processNext(0) { error("Editing ran a macro") })
            val result = activity.findViewById<TextView>(R.id.action_result)
            for ((status, title, detail) in listOf(
                Triple(ActionStatus.DENIED, "Blocked · PC macro 4", "Define this macro on the PC, then run action.allow macro.slot4."),
                Triple(ActionStatus.FAILED, "Could not run · PC macro 4", "A step may need its own grant, or another macro is running. Check the Host console."),
                Triple(ActionStatus.EXECUTED, "Macro started · PC macro 4", "Its steps run on the PC. Progress stays in the Host console.")
            )) {
                button.performClick()
                assertFalse(button.isEnabled)
                panel.complete(requireNotNull(queue.processNext(0) { request ->
                    assertEquals("macro.slot4", request.action?.id)
                    ProbeReply(feedback = ActionFeedback(status))
                }))
                assertTrue(result.text.startsWith(title))
                assertTrue(result.text.toString().endsWith(detail))
                assertTrue(button.isEnabled)
                assertNull(queue.processNext(0) { error("Duplicate macro run") })
            }
        }
    }

    @Test fun buttonsShowLiveGrantsAndStayTappable() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val panel = RemotePanel(activity)
            val macro = Button(activity).apply { text = "Work" }
            val reset = Button(activity).apply { text = "Clear" }
            val tile = activity.findViewById<LauncherTile>(R.id.increment_pc)
            fun locked(button: Button) = button.compoundDrawablesRelative[0] != null
            panel.bindCustom(listOf(macro to RemoteAction.RUN_MACRO_1, reset to RemoteAction.RESET))
            panel.update(setOf(RemoteAction.RESET))
            assertFalse(locked(macro))
            panel.attach(RemoteActions())
            assertFalse(locked(macro))

            panel.update(setOf(RemoteAction.RESET))
            assertTrue(locked(macro))
            assertTrue(macro.isEnabled)
            assertEquals("Work, blocked on the PC", macro.contentDescription)
            assertFalse(locked(reset))
            assertNull(reset.contentDescription)
            assertTrue(tile.isEnabled)
            assertTrue(tile.contentDescription.endsWith("Blocked on the PC"))

            // The lock follows the label color, so it stays readable when the theme changes the button.
            for (theme in DeckTheme.entries) {
                theme.button(macro)
                panel.applyTheme(theme)
                assertEquals(macro.textColors, macro.compoundDrawableTintList)
            }

            // A mark never replaces the Host's answer, and it survives a pending action.
            assertTrue(macro.performClick())
            assertFalse(macro.isEnabled)
            panel.update(setOf(RemoteAction.RUN_MACRO_1, RemoteAction.INCREMENT))
            assertFalse(macro.isEnabled)
            assertFalse(locked(macro))
            assertTrue(locked(reset))
            panel.complete(ActionFeedback(ActionStatus.DENIED))
            assertTrue(macro.isEnabled)
            assertFalse(tile.contentDescription.contains("Blocked"))

            // A page change keeps the marks. A lost connection clears them.
            val again = Button(activity).apply { text = "Again" }
            panel.bindCustom(listOf(again to RemoteAction.RESET))
            assertTrue(locked(again))
            panel.detach()
            assertFalse(locked(again))
            assertFalse(again.isEnabled)
        }
    }
}
