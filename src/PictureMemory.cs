using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace CustomPaintings
{
    [DataContract]
    internal sealed class RotationRecord
    {
        [DataMember] public string Path;
        [DataMember] public int Rotation;
    }

    [DataContract]
    internal sealed class PictureMemoryDocument
    {
        [DataMember(IsRequired = true)] public int Schema = 1;
        [DataMember] public List<RotationRecord> Rotations = new List<RotationRecord>();
        [DataMember] public List<string> Excluded = new List<string>();
    }

    // What the player has set for pictures themselves rather than for one painting in one save:
    // each picture's rotation, and the exclusions every random painting shares when Shared
    // exclusions is on. Kept in a small file next to the config.
    internal sealed class PictureMemory
    {
        private readonly Dictionary<string, int> rotations = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public List<string> Excluded { get; } = new List<string>();
        // False after an unreadable file, so it is left alone until the player changes something.
        public bool Writable { get; private set; } = true;
        public string Problem { get; private set; } = "";

        public bool Load(string json)
        {
            rotations.Clear();
            Excluded.Clear();
            Writable = true;
            Problem = "";
            if (string.IsNullOrEmpty(json)) return true;
            try
            {
                PictureMemoryDocument document;
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    document = (PictureMemoryDocument)new DataContractJsonSerializer(typeof(PictureMemoryDocument)).ReadObject(stream);
                if (document == null || document.Schema != 1) throw new SerializationException("unsupported picture settings schema");
                foreach (var record in document.Rotations ?? new List<RotationRecord>())
                    if (record != null && !string.IsNullOrEmpty(record.Path) && PictureFit.Rotation(record.Rotation) != 0)
                        rotations[PictureLibrary.Normalize(record.Path)] = PictureFit.Rotation(record.Rotation);
                foreach (string path in document.Excluded ?? new List<string>())
                    if (!string.IsNullOrEmpty(path) && !Excluded.Exists(entry => PictureLibrary.SamePath(entry, path)))
                        Excluded.Add(PictureLibrary.Normalize(path));
                return true;
            }
            catch (Exception ex) when (ex is SerializationException || ex is ArgumentException ||
                ex is System.Xml.XmlException || ex is FormatException || ex is InvalidCastException)
            {
                rotations.Clear();
                Excluded.Clear();
                Writable = false;
                Problem = ex.Message;
                return false;
            }
        }

        public string Serialize()
        {
            var document = new PictureMemoryDocument();
            foreach (var pair in rotations) document.Rotations.Add(new RotationRecord { Path = pair.Key, Rotation = pair.Value });
            document.Rotations.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
            document.Excluded.AddRange(Excluded);
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(PictureMemoryDocument)).WriteObject(stream, document);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        public int Rotation(string path) =>
            path != null && rotations.TryGetValue(PictureLibrary.Normalize(path), out int degrees) ? degrees : 0;

        // Only turned pictures are stored.
        public void SetRotation(string path, int degrees)
        {
            Writable = true;
            degrees = PictureFit.Rotation(degrees);
            if (degrees == 0) rotations.Remove(PictureLibrary.Normalize(path));
            else rotations[PictureLibrary.Normalize(path)] = degrees;
        }

        public void ToggleExcluded(string path)
        {
            Writable = true;
            PictureLibrary.ToggleExcluded(Excluded, path);
        }
    }
}
