using System.Runtime.InteropServices;
using System.Text;
using OpenBlock.World;

namespace OpenBlock.Graphics;

// Synthesize short cues at startup, play asynchronously without allocating during draws.
internal static class Chimes
{
    [DllImport("winmm.dll",EntryPoint="PlaySoundW",CharSet=CharSet.Unicode)]
    private static extern bool PlaySound(string name,IntPtr module,uint flags);
    private static readonly Dictionary<string,string> Paths = new();
    internal static void Prepare()
    {
        if (!OperatingSystem.IsWindows() || !GameSettings.Current.Sound) return;
        try
        {
            string dir=Path.Combine(AppContext.BaseDirectory,"cache","audio");
            Directory.CreateDirectory(dir);
            foreach(var (name,freq) in new[]{("build",236),("collect",440),("craft",659),("switch",330),("eat",294)})
            {
                string path=Path.Combine(dir,name+".wav");
                File.WriteAllBytes(path,Wave(freq));
                Paths[name]=path;
            }
        }
        catch (Exception ex) { Console.Error.WriteLine("Audio unavailable: "+ex.Message); }
    }

    internal static void Play(string name)
    {
        if (Paths.TryGetValue(name,out string? path)) PlaySound(path,IntPtr.Zero,0x20003);
    }

    internal static byte[] Wave(int hz)
    {
        const int rate=24000, samples=3600;
        using var stream=new MemoryStream();
        using var w=new BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(36+samples*2); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate);
        w.Write(rate*2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples*2);
        for(int i=0;i<samples;i++)
        {
            double t=i/(double)rate, a=Math.Tau*hz*t;
            double envelope=Math.Min(1,t*350)*Math.Exp(-32*t)*(1-i/(double)samples);
            w.Write((short)(4800*envelope*(Math.Sin(a)+.45*Math.Sin(1.5*a))));
        }
        return stream.ToArray();
    }
}
