using System;
using System.IO;
using System.Threading;

public static class FakeCaptureHelper
{
    public static int Main(string[] args)
    {
        int mode = int.Parse(args[Array.IndexOf(args, "--fps") + 1]);
        Stream stream = Console.OpenStandardOutput();
        var writer = new BinaryWriter(stream);
        if (mode == 20) { Console.Error.WriteLine("BARC error: target PID is not a Bannerlord game process"); return 2; }
        if (mode == 21) { Console.Error.WriteLine("BARC error: launcher game engine is not loaded"); return 2; }
        if (mode == 22) { Console.Error.WriteLine("BARC host=launcher-engine pid=34780"); }
        if (mode == 14) { Console.Error.WriteLine("Synthetic HDR rejection before header"); return 2; }
        if (mode == 10) { Thread.Sleep(800); return 0; }
        byte[] magic = mode == 2 ? new byte[] { 1, 2, 3, 4 } : new byte[] { 66, 65, 82, 67 };
        writer.Write(magic); writer.Write(mode == 18 ? 1 : 2); writer.Write(mode == 3 ? int.MaxValue : 2); writer.Write(2); writer.Flush();
        if (mode == 2 || mode == 3) return 0;
        if (mode == 18) return 0;
        if (mode == 16 || mode == 17 || mode == 19)
        {
            writer.Write(0); writer.Write(1L); writer.Flush();
            writer.Write(mode == 16 ? 15 : mode == 17 ? 0 : 16); writer.Write(mode == 16 ? 2L : 1L); writer.Flush(); return 0;
        }
        if (mode == 4) { writer.Write(15); writer.Write(1L); writer.Flush(); return 0; }
        if (mode == 8) { writer.Write(16); writer.Write(1L); writer.Write(new byte[3]); writer.Flush(); return 0; }
        if (mode == 11) { writer.Write(16); writer.Flush(); return 0; }
        if (mode == 12) { writer.Write(16); writer.Write(-1L); writer.Flush(); return 0; }
        int count = mode == 9 ? 100 : mode == 5 ? 2 : 1;
        for (int i = 0; i < count; i++)
        {
            byte[] frame;
            using (var data = new MemoryStream())
            {
                var packet = new BinaryWriter(data); packet.Write(16); packet.Write(mode == 5 ? 1L : i * 33333L);
                for (int j = 0; j < 16; j++) packet.Write((byte)(i + j));
                packet.Flush(); frame = data.ToArray();
            }
            if (mode == 1)
            {
                for (int j = 0; j < frame.Length; j++) { writer.Write(frame[j]); writer.Flush(); Thread.Sleep(1); }
            }
            else { writer.Write(frame); writer.Flush(); }
        }
        if (mode == 6) return 0;
        if (mode == 7) { Console.Error.WriteLine("synthetic failure"); return 17; }
        if (mode == 15)
        {
            for (int i = 1; i <= 24; i++) { Thread.Sleep(500); writer.Write(0); writer.Write(i * 500000L); writer.Flush(); }
        }
        if (mode == 13) Thread.Sleep(9000);
        else Console.ReadLine();
        return 0;
    }
}
