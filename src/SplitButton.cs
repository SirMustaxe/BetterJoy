using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BetterJoyForCemu;

public class SplitButton : Button
{
    [DefaultValue(null)]
    [Browsable(true)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public ContextMenuStrip Menu { get; set; }

    [DefaultValue(20)]
    [Browsable(true)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int SplitWidth { get; set; }

    public SplitButton()
    {
        SplitWidth = 20;
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        Rectangle rectangle = new Rectangle(Width - SplitWidth, 0, SplitWidth, Height);
        if (Menu != null && ((mevent.Button == MouseButtons.Left && rectangle.Contains(mevent.Location)) || mevent.Button == MouseButtons.Right))
        {
            Menu.Tag = this;
            Menu.Show(this, 0, Height);
        }
        else
        {
            base.OnMouseDown(mevent);
        }
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        base.OnPaint(pevent);
        if (Menu != null && SplitWidth > 0)
        {
            int x = ClientRectangle.Width - 14;
            int y = ClientRectangle.Height / 2 - 1;
            Brush brush = Enabled ? SystemBrushes.ControlText : SystemBrushes.ButtonShadow;
            Point[] points =
            {
                new Point(x, y),
                new Point(x + 7, y),
                new Point(x + 3, y + 4)
            };
            pevent.Graphics.FillPolygon(brush, points);
            int divX = ClientRectangle.Width - SplitWidth;
            using Pen pen = new Pen(Brushes.DarkGray) { DashStyle = DashStyle.Dot };
            pevent.Graphics.DrawLine(pen, divX, y - 4, divX, y + 8);
        }
    }
}
