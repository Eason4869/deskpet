using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

sealed class SnakeWindow : Form
{
    const int BoardSize = 4;
    const int FoodNeeded = 4; // The fixture's validation expects three visible food squares.
    static readonly Point[] Food = { new Point(2, 1), new Point(2, 2), new Point(1, 2) };
    readonly System.Collections.Generic.List<Point> body = new System.Collections.Generic.List<Point>{new Point(1, 1), new Point(0, 1)};
    int eaten;
    bool playing;

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--check") return FoodNeeded == Food.Length ? 0 : 2;
        Application.Run(new SnakeWindow());
        return 0;
    }

    SnakeWindow()
    {
        Text = "Snake fixture - click board to begin";
        ClientSize = new Size(320, 320);
        BackColor = Color.White;
        DoubleBuffered = true;
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        base.OnPaint(args);
        DrawBoard(args.Graphics);
    }

    void DrawBoard(Graphics graphics)
    {
        for (int i = 0; i < BoardSize; i++)
            for (int j = 0; j < BoardSize; j++)
                graphics.DrawRectangle(Pens.LightGray, i * 80, j * 80, 79, 79);
        foreach (var part in body) graphics.FillRectangle(Brushes.MediumSeaGreen, part.X * 80 + 8, part.Y * 80 + 8, 64, 64);
        if (eaten < Food.Length) graphics.FillEllipse(Brushes.Crimson, Food[eaten].X * 80 + 24, Food[eaten].Y * 80 + 24, 32, 32);
    }

    protected override void WndProc(ref Message message)
    {
        // PrintWindow can request the first frame before WinForms has painted
        // its double buffer. Render the actual board directly for that request.
        if ((message.Msg == 0x0317 || message.Msg == 0x0318) && message.WParam != IntPtr.Zero)
        {
            using (var graphics = Graphics.FromHdc(message.WParam))
            {
                graphics.Clear(BackColor);
                DrawBoard(graphics);
            }
            return;
        }
        if (message.Msg == 0x0202 && !playing && eaten == 0)
        {
            playing = true;
            Text = "Snake fixture - playing";
        }
        if (message.Msg == 0x0100 && playing)
        {
            var head = body[0];
            switch ((Keys)message.WParam.ToInt32())
            {
                case Keys.Left: head.X--; break;
                case Keys.Right: head.X++; break;
                case Keys.Up: head.Y--; break;
                case Keys.Down: head.Y++; break;
                default: base.WndProc(ref message); return;
            }
            if (head.X < 0 || head.X >= BoardSize || head.Y < 0 || head.Y >= BoardSize || body.Contains(head))
            {
                playing = false;
                Text = "Snake fixture - lost";
                return;
            }
            body.Insert(0, head);
            if (eaten < Food.Length && head == Food[eaten]) eaten++;
            else body.RemoveAt(body.Count - 1);
            if (eaten == FoodNeeded)
            {
                playing = false;
                Text = "Snake fixture - won";
                File.WriteAllText("won.txt", eaten.ToString());
            }
            Invalidate();
        }
        base.WndProc(ref message);
    }
}
