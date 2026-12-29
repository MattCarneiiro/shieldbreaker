namespace ShieldBreaker.Desktop;

/// <summary>
/// A list with check boxes that ignores a double click on a row. Windows would flip the box, so a permission could be
/// allowed by accident. The box and the space bar change it.
/// </summary>
internal sealed class PermissionList : ListView
{
    private const int LeftDoubleClick = 0x0203;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == LeftDoubleClick)
        {
            long position = m.LParam.ToInt64();
            var point = new Point((short)position, (short)(position >> 16));
            if (HitTest(point).Location != ListViewHitTestLocations.StateImage) return;
        }
        base.WndProc(ref m);
    }
}
