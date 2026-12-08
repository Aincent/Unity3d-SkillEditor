using SkillEditor.Data;
using UnityEngine;

namespace SkillEditor.GraphView
{
    public static class SkillEditorStyles
    {
        public static readonly Color Background = new Color(0.12f, 0.14f, 0.19f);
        public static readonly Color GridLineMinor = new Color(0.17f, 0.2f, 0.26f);
        public static readonly Color ExecEdge = new Color(0.55f, 0.92f, 0.99f);
        public static readonly Color DataEdge = new Color(0.64f, 0.9f, 0.21f);

        public static Color CategoryColor(ActionDefinition def)
        {
            if (def == null || def.CategoryPath == null || def.CategoryPath.Count == 0)
            {
                return new Color(0.25f, 0.28f, 0.35f);
            }

            switch (def.CategoryPath[0])
            {
                case "Trigger": return new Color(0.55f, 0.2f, 0.2f);
                case "Action": return new Color(0.2f, 0.35f, 0.55f);
                case "ValueNode": return new Color(0.2f, 0.45f, 0.3f);
                case "Condition": return new Color(0.5f, 0.45f, 0.15f);
                case "State": return new Color(0.35f, 0.2f, 0.5f);
                case "Math":
                case "Logic": return new Color(0.2f, 0.42f, 0.42f);
                case "Space":
                case "List": return new Color(0.42f, 0.3f, 0.5f);
                case "Variable": return new Color(0.5f, 0.32f, 0.18f);
                case "Branch": return new Color(0.36f, 0.36f, 0.4f);
                case "VFX Point": return new Color(0.45f, 0.25f, 0.4f);
                default: return new Color(0.25f, 0.28f, 0.35f);
            }
        }

        public static Color ParamTypeColor(string paramType)
        {
            if (string.IsNullOrEmpty(paramType))
            {
                return new Color(0.58f, 0.64f, 0.72f);
            }

            switch (paramType.ToLowerInvariant())
            {
                case "bool": return new Color(0.96f, 0.62f, 0.04f);
                case "int": return new Color(0.38f, 0.65f, 0.98f);
                case "number": return new Color(0.22f, 0.74f, 0.97f);
                case "enum": return new Color(0.66f, 0.55f, 0.98f);
                case "list_int": return new Color(0.2f, 0.83f, 0.6f);
                case "string": return new Color(0.96f, 0.45f, 0.71f);
                case "entity": return new Color(0.98f, 0.8f, 0.3f);
                case "entity_list": return new Color(0.98f, 0.55f, 0.25f);
                default: return new Color(0.58f, 0.64f, 0.72f);
            }
        }
    }
}
