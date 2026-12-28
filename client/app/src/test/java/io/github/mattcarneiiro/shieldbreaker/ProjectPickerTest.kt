package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.widget.Button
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
}
