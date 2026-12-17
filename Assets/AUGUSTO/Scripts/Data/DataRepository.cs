using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RecordingData
{
    /// <summary>
    /// Gestão local (offline) de voluntários, tipos de exercício e gravações.
    ///
    /// Estrutura em disco:
    ///   root/volunteers.json
    ///   root/exercise_types.json
    ///   root/recordings/{recordingId}/meta.json (+ rgb/ e depth/)
    ///
    /// Fluxo de uma gravação:
    ///   1. ValidateNewRecording(...)  (opcional, para validar na UI enquanto o utilizador preenche)
    ///   2. BeginSession(...)          valida tudo, reserva o ID e cria a pasta; só então se grava
    ///   3. session.NextFrame()        em cada frame
    ///   4. FinalizeSession(session)   ou DiscardSession(session)
    ///
    /// Não é thread-safe: usar a partir da main thread (ou serializar o acesso).
    /// </summary>
    public class DataRepository
    {
        const string MetaFileName = "meta.json";

        // Começa por letra/número; depois letras, números, _ - . (seguro para nomes de pasta).
        static readonly Regex RecordingIdRegex =
            new Regex(@"^[\p{L}\p{N}][\p{L}\p{N}_\-\.]{0,63}$", RegexOptions.Compiled);

        readonly string _recordingsRoot;
        readonly string _volunteersPath;
        readonly string _exerciseTypesPath;
        readonly List<Volunteer> _volunteers;
        readonly List<ExerciseType> _exerciseTypes;
        readonly List<RecordingMeta> _recordings = new List<RecordingMeta>();

        public static string DefaultRoot => Path.Combine(Application.persistentDataPath, "Data");

        public DataRepository(string rootPath)
        {
            Directory.CreateDirectory(rootPath);
            _recordingsRoot = Path.Combine(rootPath, "recordings");
            Directory.CreateDirectory(_recordingsRoot);

            _volunteersPath = Path.Combine(rootPath, "volunteers.json");
            _exerciseTypesPath = Path.Combine(rootPath, "exercise_types.json");

            _volunteers = LoadList<Volunteer>(_volunteersPath);
            _exerciseTypes = LoadList<ExerciseType>(_exerciseTypesPath);
            ScanRecordings();
        }

        // ---------------------------------------------------------------- Voluntários

        public List<Volunteer> GetVolunteers() => _volunteers.ToList();

        public Volunteer GetVolunteer(string id) =>
            _volunteers.FirstOrDefault(v => SameText(v.Id, id));

        public Volunteer AddVolunteer(string id, Gender gender)
        {
            id = (id ?? "").Trim();
            if (id.Length == 0 || id.Length > 64)
                throw new DataException(DataError.InvalidId, "O ID do voluntário deve ter entre 1 e 64 caracteres.");
            if (GetVolunteer(id) != null)
                throw new DataException(DataError.DuplicateId, $"Já existe um voluntário com o ID '{id}'.");

            var volunteer = new Volunteer { Id = id, Gender = gender, CreatedAt = DateTime.UtcNow };
            _volunteers.Add(volunteer);
            Persist(_volunteers, _volunteersPath, () => _volunteers.Remove(volunteer));
            return volunteer;
        }

        public void DeleteVolunteer(string id)
        {
            var volunteer = GetVolunteer(id)
                ?? throw new DataException(DataError.VolunteerNotFound, "Voluntário não encontrado.");
            if (_recordings.Any(r => SameText(r.VolunteerId, volunteer.Id)))
                throw new DataException(DataError.InUse, "Este voluntário tem gravações associadas.");

            _volunteers.Remove(volunteer);
            Persist(_volunteers, _volunteersPath, () => _volunteers.Add(volunteer));
        }

        // ---------------------------------------------------------------- Tipos de exercício

        public List<ExerciseType> GetExerciseTypes() => _exerciseTypes.ToList();

        public ExerciseType GetExerciseType(int id) =>
            _exerciseTypes.FirstOrDefault(e => e.Id == id);

        public ExerciseType AddExerciseType(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name.Length > 100)
                throw new DataException(DataError.InvalidName, "O nome do exercício deve ter entre 1 e 100 caracteres.");
            if (_exerciseTypes.Any(e => SameText(e.Name, name)))
                throw new DataException(DataError.DuplicateName, $"Já existe o exercício '{name}'.");

            var exercise = new ExerciseType
            {
                Id = (_exerciseTypes.Count == 0 ? 0 : _exerciseTypes.Max(e => e.Id)) + 1,
                Name = name,
                CreatedAt = DateTime.UtcNow
            };
            _exerciseTypes.Add(exercise);
            Persist(_exerciseTypes, _exerciseTypesPath, () => _exerciseTypes.Remove(exercise));
            return exercise;
        }

        public void DeleteExerciseType(int id)
        {
            var exercise = GetExerciseType(id)
                ?? throw new DataException(DataError.ExerciseTypeNotFound, "Tipo de exercício não encontrado.");
            if (_recordings.Any(r => r.ExerciseTypeId == id))
                throw new DataException(DataError.InUse, "Este exercício tem gravações associadas.");

            _exerciseTypes.Remove(exercise);
            Persist(_exerciseTypes, _exerciseTypesPath, () => _exerciseTypes.Add(exercise));
        }

        // ---------------------------------------------------------------- Gravações

        public List<RecordingMeta> GetRecordings() => _recordings.ToList();

        public List<RecordingMeta> GetRecordingsByVolunteer(string volunteerId) =>
            _recordings.Where(r => SameText(r.VolunteerId, volunteerId)).ToList();

        public List<RecordingMeta> GetRecordingsByExercise(int exerciseTypeId) =>
            _recordings.Where(r => r.ExerciseTypeId == exerciseTypeId).ToList();

        public RecordingMeta GetRecording(string id) =>
            _recordings.FirstOrDefault(r => SameText(r.Id, id));

        public bool RecordingIdExists(string id) => GetRecording(id) != null;

        /// <summary>Verifica o formato do ID (seguro para ser usado como nome de pasta).</summary>
        public static bool IsValidRecordingId(string id) =>
            id != null && RecordingIdRegex.IsMatch(id) && !id.EndsWith(".");

        public string GetRecordingFolder(string id) => Path.Combine(_recordingsRoot, id);

        /// <summary>
        /// Valida todos os dados de uma nova gravação (formato e unicidade do ID, voluntário,
        /// exercício e lateralidade). Lança DataException se algo estiver errado.
        /// Pode ser chamado pela UI antes de BeginSession, por exemplo para ativar o botão "Gravar".
        /// </summary>
        public void ValidateNewRecording(string id, string volunteerId, int exerciseTypeId, Laterality laterality)
        {
            id = (id ?? "").Trim();
            if (!IsValidRecordingId(id))
                throw new DataException(DataError.InvalidId,
                    "O ID só pode ter letras, números, '-', '_' e '.', até 64 caracteres, e começar por letra ou número.");
            if (RecordingIdExists(id) || Directory.Exists(GetRecordingFolder(id)))
                throw new DataException(DataError.DuplicateId, $"Já existe uma gravação com o ID '{id}'.");
            if (GetVolunteer(volunteerId) == null)
                throw new DataException(DataError.VolunteerNotFound, "Voluntário não encontrado.");
            if (GetExerciseType(exerciseTypeId) == null)
                throw new DataException(DataError.ExerciseTypeNotFound, "Tipo de exercício não encontrado.");
            if (!Enum.IsDefined(typeof(Laterality), laterality))
                throw new DataException(DataError.InvalidLaterality, "Lateralidade inválida.");
        }

        /// <summary>
        /// Valida tudo, reserva o ID e cria a pasta da gravação (com meta.json em estado "Recording").
        /// Só depois de esta chamada ter sucesso é que a captura de frames deve começar.
        /// </summary>
        public RecordingSession BeginSession(string id, string volunteerId, int exerciseTypeId, Laterality laterality)
        {
            id = (id ?? "").Trim();
            ValidateNewRecording(id, volunteerId, exerciseTypeId, laterality);

            var now = DateTime.UtcNow;
            var meta = new RecordingMeta
            {
                Id = id,
                VolunteerId = GetVolunteer(volunteerId).Id,
                ExerciseTypeId = exerciseTypeId,
                Laterality = laterality,
                Status = RecordingStatus.Recording,
                StartedAt = now,
                CreatedAt = now
            };

            string folder = GetRecordingFolder(id);
            Directory.CreateDirectory(Path.Combine(folder, "rgb"));
            Directory.CreateDirectory(Path.Combine(folder, "depth"));
            try
            {
                JsonFile.WriteAtomic(Path.Combine(folder, MetaFileName), meta);
            }
            catch
            {
                Directory.Delete(folder, true);
                throw;
            }

            _recordings.Add(meta);
            return new RecordingSession(meta, folder);
        }

        /// <summary>Conclui a gravação: grava o número de frames, a hora de fim e o estado "Completed".</summary>
        public RecordingMeta FinalizeSession(RecordingSession session)
        {
            if (session == null || session.Closed || !Directory.Exists(session.FolderPath))
                throw new DataException(DataError.InvalidSession, "A sessão de gravação não é válida.");

            var meta = session.Meta;
            meta.FrameCount = session.FrameCount;
            meta.EndedAt = DateTime.UtcNow;
            meta.Status = RecordingStatus.Completed;

            try
            {
                JsonFile.WriteAtomic(Path.Combine(session.FolderPath, MetaFileName), meta);
            }
            catch
            {
                meta.Status = RecordingStatus.Recording;
                throw;
            }

            session.Closed = true;
            return meta;
        }

        /// <summary>Descarta uma gravação em curso: apaga a pasta e liberta o ID.</summary>
        public void DiscardSession(RecordingSession session)
        {
            if (session == null || session.Closed) return;

            if (Directory.Exists(session.FolderPath))
                Directory.Delete(session.FolderPath, true);
            _recordings.Remove(session.Meta);
            session.Closed = true;
        }

        public void DeleteRecording(string id)
        {
            var meta = GetRecording(id)
                ?? throw new DataException(DataError.RecordingNotFound, "Gravação não encontrada.");

            string folder = GetRecordingFolder(meta.Id);
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
            _recordings.Remove(meta);
        }

        /// <summary>
        /// Gravações que ficaram em estado "Recording" (a app fechou a meio). Chamar ao arrancar,
        /// antes de iniciar qualquer sessão, para a UI decidir o que fazer com elas.
        /// </summary>
        public List<RecordingMeta> GetIncompleteRecordings() =>
            _recordings.Where(r => r.Status == RecordingStatus.Recording).ToList();

        /// <summary>Apaga todas as gravações incompletas. Só chamar ao arrancar, nunca com uma sessão ativa.</summary>
        public int CleanupIncompleteRecordings()
        {
            int removed = 0;
            foreach (var meta in GetIncompleteRecordings())
            {
                try { DeleteRecording(meta.Id); removed++; }
                catch (Exception e) { Debug.LogWarning($"Não foi possível apagar '{meta.Id}': {e.Message}"); }
            }
            return removed;
        }

        // ---------------------------------------------------------------- Internos

        void ScanRecordings()
        {
            foreach (string dir in Directory.GetDirectories(_recordingsRoot))
            {
                string name = Path.GetFileName(dir);
                string metaPath = Path.Combine(dir, MetaFileName);
                if (!File.Exists(metaPath))
                {
                    Debug.LogWarning($"Pasta '{name}' sem {MetaFileName}; ignorada.");
                    continue;
                }

                try
                {
                    var meta = JsonFile.Read<RecordingMeta>(metaPath);
                    if (meta != null && !string.IsNullOrEmpty(meta.Id)) _recordings.Add(meta);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"{MetaFileName} inválido em '{name}': {e.Message}");
                }
            }
        }

        static List<T> LoadList<T>(string path)
        {
            if (!File.Exists(path) && !File.Exists(path + ".bak")) return new List<T>();

            if (File.Exists(path))
            {
                try
                {
                    return JsonFile.Read<List<T>>(path) ?? new List<T>();
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Falha a ler '{path}': {e.Message}. A usar a cópia de segurança.");
                }
            }

            return JsonFile.Read<List<T>>(path + ".bak") ?? new List<T>();
        }

        static void Persist<T>(List<T> list, string path, Action undo)
        {
            try { JsonFile.WriteAtomic(path, list); }
            catch { undo(); throw; }
        }

        // Comparação sem distinguir maiúsculas: evita IDs como "A1" e "a1" (pastas iguais em Windows/macOS).
        static bool SameText(string a, string b) =>
            string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
