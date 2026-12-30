using System.IO;
using System.Resources;

// Mete la letra (Inter) en un .resources como los que genera WPF, para poder usarla sin instalarla:
// MakeLetra.exe salida.resources a.ttf b.ttf…
static class MakeLetra
{
    static void Main(string[] a)
    {
        using (var w = new ResourceWriter(a[0]))
            for (int i = 1; i < a.Length; i++)
                w.AddResource("letra/" + Path.GetFileName(a[i]).ToLowerInvariant(), new MemoryStream(File.ReadAllBytes(a[i])), true);
    }
}
