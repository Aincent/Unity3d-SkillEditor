using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace SkillEditor.Editor
{
    [Serializable]
    public sealed class SkillEditorStateData
    {
        public List<string> ExcelPathItems { get; set; } = new List<string>();
        public string ExcelPathCurrent { get; set; } = string.Empty;
        public string SkillSearchText { get; set; } = "30001";
        public string SkillSelected { get; set; } = string.Empty;
        public string SaveName { get; set; } = string.Empty;
    }

    public static class SkillEditorState
    {
        private static readonly string StateDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".skilleditor");

        public static string DefaultSkillPath => Path.Combine(StateDir, "skill_graph.json");
        public static string EditorStatePath => Path.Combine(StateDir, "editor_state.json");

        public static void Save(SkillEditorStateData state)
        {
            try
            {
                Directory.CreateDirectory(StateDir);
                File.WriteAllText(EditorStatePath, JsonConvert.SerializeObject(state, Formatting.Indented));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SkillEditor] 保存状态失败: " + ex.Message);
            }
        }

        public static SkillEditorStateData Load()
        {
            try
            {
                if (!File.Exists(EditorStatePath))
                {
                    return new SkillEditorStateData();
                }

                return JsonConvert.DeserializeObject<SkillEditorStateData>(File.ReadAllText(EditorStatePath))
                       ?? new SkillEditorStateData();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SkillEditor] 读取状态失败: " + ex.Message);
                return new SkillEditorStateData();
            }
        }
    }
}
