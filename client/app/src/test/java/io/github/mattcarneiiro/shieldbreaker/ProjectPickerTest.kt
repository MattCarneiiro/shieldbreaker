package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.View
import android.widget.Button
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
@Config(sdk = [24, 35])
class ProjectPickerTest {
    @Test fun listsSelectsClearsAndResetsOnDisconnect() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val control = activity.findViewById<Button>(R.id.projects)
            val picker = ProjectPicker(control)
            val requests = ProjectRequests()
            val names = listOf("ShieldBreaker", "Notes")
            assertFalse(control.isEnabled)
            picker.attach(requests)
            assertTrue(control.isEnabled)
            control.performClick()
            assertFalse(control.isEnabled)
            assertEquals(ProjectCommand.ListAvailable, requests.take())
            picker.receive(ProjectReply(names, null, ProjectStatus.LISTED))
            val dialog = ShadowAlertDialog.getLatestAlertDialog()
            shadowOf(dialog).clickOnItem(1)
            shadowOf(Looper.getMainLooper()).idle()
            assertEquals(ProjectCommand.Select("Notes"), requests.take())
            picker.receive(ProjectReply(names, "Notes", ProjectStatus.SELECTED))
            assertEquals("Projects, selected: Notes", control.contentDescription)

            control.performClick()
            assertEquals(ProjectCommand.ListAvailable, requests.take())
            picker.receive(ProjectReply(names, "Notes", ProjectStatus.LISTED))
            val selected = ShadowAlertDialog.getLatestAlertDialog()
            assertEquals(1, selected.listView.checkedItemPosition)
            // Every button keeps its room when the labels are too wide for the bar of the platform.
            val decor = selected.window!!.decorView
            repeat(2) {
                decor.measure(View.MeasureSpec.makeMeasureSpec(300, View.MeasureSpec.EXACTLY),
                    View.MeasureSpec.makeMeasureSpec(470, View.MeasureSpec.AT_MOST))
                decor.layout(0, 0, decor.measuredWidth, decor.measuredHeight)
            }
            for (which in listOf(AlertDialog.BUTTON_NEUTRAL, AlertDialog.BUTTON_NEGATIVE, AlertDialog.BUTTON_POSITIVE)) {
                val button = selected.getButton(which)
                assertTrue("$which: ${button.width} x ${button.height}", button.width >= 48 && button.height >= 48)
            }
            selected.getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
            shadowOf(Looper.getMainLooper()).idle()
            assertEquals(ProjectCommand.Clear, requests.take())
            picker.receive(ProjectReply(names, null, ProjectStatus.CLEARED))
            assertNull(control.contentDescription)

            control.performClick()
            assertEquals(ProjectCommand.ListAvailable, requests.take())
            picker.receive(ProjectReply(emptyList(), null, ProjectStatus.LISTED))
            val empty = ShadowAlertDialog.getLatestAlertDialog()
            assertTrue(empty.isShowing)
            picker.detach()
            assertFalse(empty.isShowing)
            assertFalse(control.isEnabled)
        }
    }

    @Test fun remembersOnlyASelectionThatTheUserMadeOrCleared() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val picker = ProjectPicker(controller.get().findViewById(R.id.projects))
            val requests = ProjectRequests()
            val remembered = mutableListOf<String?>()
            val names = listOf("Notes")
            picker.onRemember = { remembered.add(it) }
            picker.attach(requests)
            assertTrue(picker.select("Gone") {})
            requests.take()
            picker.receive(ProjectReply(names, null, ProjectStatus.UNAVAILABLE))
            assertTrue(remembered.isEmpty())
            assertTrue(picker.select("Notes") {})
            requests.take()
            picker.receive(ProjectReply(names, "Notes", ProjectStatus.SELECTED))
            controller.get().findViewById<Button>(R.id.projects).performClick()
            requests.take()
            picker.receive(ProjectReply(names, "Notes", ProjectStatus.LISTED))
            ShadowAlertDialog.getLatestAlertDialog().getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
            shadowOf(Looper.getMainLooper()).idle()
            requests.take()
            picker.receive(ProjectReply(names, null, ProjectStatus.CLEARED))
            assertEquals(listOf("Notes", null), remembered)
        }
    }

    @Test fun selectedProjectCanRequestAndRefreshGitStatus() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val control = controller.get().findViewById<Button>(R.id.projects)
            val picker = ProjectPicker(control)
            val requests = ProjectRequests()
            picker.attach(requests)
            control.performClick()
            assertEquals(ProjectCommand.ListAvailable, requests.take())
            picker.receive(ProjectReply(listOf("Notes"), "Notes", ProjectStatus.LISTED))
            ShadowAlertDialog.getLatestAlertDialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            shadowOf(Looper.getMainLooper()).idle()
            assertEquals(ProjectCommand.GitStatus, requests.take())
            picker.receiveGit(GitStatusReply(GitStatusCode.OK, GitSummary("Notes", "main", false, 1, 2, 3, 0)))
            val status = ShadowAlertDialog.getLatestAlertDialog()
            val summary = status.findViewById<TextView>(android.R.id.message).text
            assertTrue(summary.contains("Branch · main"))
            assertTrue(summary.contains("Staged · 1"))
            assertTrue(summary.contains("Untracked entries · 3"))
            status.getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
            shadowOf(Looper.getMainLooper()).idle()
            assertEquals(ProjectCommand.GitStatus, requests.take())
            picker.receiveGit(GitStatusReply(GitStatusCode.NO_PROJECT))
            assertNull(control.contentDescription)
            picker.detach()
            assertFalse(ShadowAlertDialog.getLatestAlertDialog().isShowing)
        }
    }
}
