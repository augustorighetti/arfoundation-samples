using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace RecordingData
{
    /// <summary>
    /// Escrita segura: grava num .tmp, força o flush para o disco e substitui o original,
    /// mantendo uma cópia .bak. Se a app fechar a meio, o ficheiro anterior fica intacto.
    /// </summary>
    internal static class JsonFile
    {
        static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            DateTimeZoneHandling = DateTimeZoneHandling.Utc
        };

        public static T Read<T>(string path)
        {
            return JsonConvert.DeserializeObject<T>(File.ReadAllText(path, Encoding.UTF8), Settings);
        }

        public static void WriteAtomic(string path, object value)
        {
            string json = JsonConvert.SerializeObject(value, Settings);
            string tmp = path + ".tmp";

            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                fs.Flush(true);
            }

            if (!File.Exists(path))
            {
                File.Move(tmp, path);
                return;
            }

            try
            {
                File.Replace(tmp, path, path + ".bak");
            }
            catch (Exception)
            {
                // Alguns sistemas de ficheiros/plataformas não suportam File.Replace.
                File.Copy(path, path + ".bak", true);
                File.Delete(path);
                File.Move(tmp, path);
            }
        }
    }
}
