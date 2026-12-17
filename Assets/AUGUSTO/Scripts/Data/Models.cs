using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace RecordingData
{
    [JsonConverter(typeof(StringEnumConverter))]
    public enum Laterality
    {
        Direita,
        Esquerda,
        Bilateral
    }

    [JsonConverter(typeof(StringEnumConverter))]
    public enum Gender
    {
        Masculino,
        Feminino,
        Outro
    }

    public class Volunteer
    {
        public string Id { get; set; }
        public DateTime CreatedAt { get; set; }
        public Gender Gender { get; set; }
    }

    public class ExerciseType
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    [JsonConverter(typeof(StringEnumConverter))]
    public enum RecordingStatus
    {
        Recording,   // em curso (ou interrompida, se a app fechou a meio)
        Completed
    }

    /// <summary>Conteúdo do meta.json de cada gravação.</summary>
    public class RecordingMeta
    {
        public int SchemaVersion { get; set; } = 1;
        public string Id { get; set; }
        public string VolunteerId { get; set; }
        public int ExerciseTypeId { get; set; }
        public Laterality Laterality { get; set; }
        public RecordingStatus Status { get; set; }
        public int FrameCount { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime EndedAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public enum DataError
    {
        InvalidId,
        DuplicateId,
        InvalidName,
        DuplicateName,
        VolunteerNotFound,
        ExerciseTypeNotFound,
        RecordingNotFound,
        InvalidLaterality,
        InUse,
        InvalidSession
    }

    /// <summary>Erro de validação com um código que a UI pode traduzir em mensagem.</summary>
    public class DataException : Exception
    {
        public DataError Error { get; }

        public DataException(DataError error, string message) : base(message)
        {
            Error = error;
        }
    }
}
