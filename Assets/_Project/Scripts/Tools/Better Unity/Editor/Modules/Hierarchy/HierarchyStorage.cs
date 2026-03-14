using System.IO;
using UnityEngine;

namespace LazyCat.BetterUnity
{
    public static class HierarchyStorage
    {
        static readonly string FilePath = "ProjectSettings/BetterUnity_Hierarchy.json";
        static HierarchyDatabase _db;

        public static HierarchyDatabase DB
        {
            get
            {
                if (_db == null) Load();
                return _db;
            }
        }

        public static void Load()
        {
            if (File.Exists(FilePath))
            {
                try
                {
                    var loaded = JsonUtility.FromJson<HierarchyDatabase>(File.ReadAllText(FilePath));
                    if (loaded.items == null)
                        loaded.items = new System.Collections.Generic.List<HierarchyItemData>();
                    _db = loaded;
                }
                catch { _db = new HierarchyDatabase(); }
            }
            else
            {
                _db = new HierarchyDatabase();
            }
        }

        public static void Save()
        {
            if (_db == null) return;
            File.WriteAllText(FilePath, JsonUtility.ToJson(_db, true));
        }
    }
}
