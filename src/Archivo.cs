using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace ValleTokens
{
    // Cambia archivos que también escriben otros programas (los ajustes y la sesión de Claude y de Codex) sin perder lo suyo.
    // No sirve File.Replace: entre quitar el que hay y poner el nuevo, el nombre queda libre un instante y, si otro escribe
    // entonces, lo suyo se pierde sin aviso. Aquí se compara y se escribe sin soltar el archivo.
    static class Archivo
    {
        // Sin dejar que otro escriba en él mientras se lee
        public static byte[] Leer(string ruta)
        {
            using (var f = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) return Todo(f);
        }

        static byte[] Todo(FileStream f)
        {
            using (var m = new MemoryStream()) { f.CopyTo(m); return m.ToArray(); }
        }

        // antes: lo que se leyó, o null si no existía. false si entretanto lo ha cambiado otro: entonces queda lo del otro.
        public static bool Cambiar(string ruta, byte[] antes, byte[] nuevo)
        {
            if (antes == null) return Crear(ruta, nuevo);
            // Mientras está abierto nadie más puede escribir en él. Sí sustituirlo por otro (Delete): entonces lo de aquí va al
            // que ya no está, y se ve al volver a leer.
            using (var f = new FileStream(ruta, FileMode.Open, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete, 1))
            {
                if (!Todo(f).SequenceEqual(antes)) return false;
                try { Escribir(f, nuevo, antes.Length); }
                catch (IOException) { Escribir(f, antes, 0); throw; }      // sin sitio en el disco, por ejemplo: como estaba
            }
            try { byte[] hay = Leer(ruta); return hay.Take(nuevo.Length).SequenceEqual(nuevo) && hay.Skip(nuevo.Length).All(x => x == ' '); }
            catch (IOException) { return false; }
        }

        // De una vez, y con espacios hasta lo que ocupaba: así es muy difícil que quien lo lea justo entonces se lo encuentre a medias
        static void Escribir(FileStream f, byte[] b, long ocupaba)
        {
            var todo = b.Concat(Enumerable.Repeat((byte)' ', (int)Math.Max(0, ocupaba - b.Length))).ToArray();
            f.Position = 0;
            f.Write(todo, 0, todo.Length);
            f.Flush(true);
            // Si el antivirus lo está mirando no deja acortarlo: se quedan los espacios del final, que no cambian nada
            for (int i = 0; i < 5 && f.Length > b.Length; i++)
                try { f.SetLength(b.Length); } catch (IOException) { Thread.Sleep(2); }
        }

        static bool Crear(string ruta, byte[] nuevo)
        {
            string aparte = ruta + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".valletokens";
            try
            {
                File.WriteAllBytes(aparte, nuevo);
                try { File.Move(aparte, ruta); return true; }
                catch (IOException) { if (File.Exists(ruta)) return false; throw; }
            }
            finally { File.Delete(aparte); }
        }
    }
}
