using System;
using System.IO;

namespace RecordingData
{
    public readonly struct FramePaths
    {
        public readonly string Rgb;
        public readonly string Depth;

        public FramePaths(string rgb, string depth)
        {
            Rgb = rgb;
            Depth = depth;
        }
    }

    /// <summary>
    /// Gravação em curso. É criada por DataRepository.BeginSession, que já validou todos os dados
    /// e reservou o ID. Os frames vão diretamente para a pasta final da gravação.
    /// </summary>
    public class RecordingSession
    {
        public RecordingMeta Meta { get; }
        public string FolderPath { get; }
        public int FrameCount { get; private set; }
        public bool Closed { get; internal set; }

        public string Id => Meta.Id;
        public DateTime StartedAt => Meta.StartedAt;
        public string RgbDir => Path.Combine(FolderPath, "rgb");
        public string DepthDir => Path.Combine(FolderPath, "depth");

        internal RecordingSession(RecordingMeta meta, string folderPath)
        {
            Meta = meta;
            FolderPath = folderPath;
        }

        /// <summary>Reserva o próximo índice de frame e devolve os caminhos onde gravar RGB e profundidade.</summary>
        public FramePaths NextFrame(string rgbExt = "jpg", string depthExt = "png")
        {
            if (Closed) throw new InvalidOperationException("A sessão já foi fechada.");

            FrameCount++;
            string name = FrameCount.ToString("D6");
            return new FramePaths(
                Path.Combine(RgbDir, name + "." + rgbExt),
                Path.Combine(DepthDir, name + "." + depthExt));
        }
    }
}
