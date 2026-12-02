using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
static class CrearIcono {
    static void Main(string[] args) {
        int[] sizes = {16, 20, 24, 32, 40, 48, 64, 128, 256};
        var entries = new byte[sizes.Length][];
        for(int i = 0; i < sizes.Length; i++) entries[i] = Draw(sizes[i]);
        using(var writer = new BinaryWriter(File.Create(args[0]))) {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for(int i=0; i<sizes.Length; i++) {
                writer.Write(unchecked((byte)sizes[i]));
                writer.Write(unchecked((byte)sizes[i]));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(entries[i].Length);
                writer.Write(offset);
                offset += entries[i].Length;
            }
            foreach(var entry in entries) writer.Write(entry);
        }
    }
    static byte[] Draw(int size) {
        using(var bitmap = new Bitmap(size,size,PixelFormat.Format32bppArgb))
        using(var g = Graphics.FromImage(bitmap))
        using(var bubble = new GraphicsPath())
        using(var accent = new Pen(Color.FromArgb(167,245,210), 6))
        using(var mark = new Pen(Color.FromArgb(248,255,253), 8))
        using(var shade = new LinearGradientBrush(new Rectangle(0,0,64,64),Color.FromArgb(20,117,104),Color.FromArgb(13,60,79),45f))
        using(var buffer = new MemoryStream()) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size/64f,size/64f);
            bubble.AddArc(3,3,23,23,180,90);
            bubble.AddArc(38,3,23,23,270,90);
            bubble.AddArc(38,33,23,23,0,90);
            bubble.AddLine(34,56,21,62);
            bubble.AddLine(21,62,21,56);
            bubble.AddArc(3,33,23,23,90,90);
            bubble.CloseFigure();
            g.FillPath(shade,bubble);
            mark.StartCap = mark.EndCap = LineCap.Round;
            mark.LineJoin = LineJoin.Round;
            g.DrawLines(mark,new[] {new Point(17,32),new Point(27,41),new Point(47,23)});
            accent.StartCap = accent.EndCap = LineCap.Round;
            g.DrawLine(accent,34,17,42,12);
            bitmap.Save(buffer,ImageFormat.Png);
            return buffer.ToArray();
        }
    }
}
