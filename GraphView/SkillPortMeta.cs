using SkillEditor.Data;

namespace SkillEditor.GraphView
{
    public enum SkillPortRole
    {
        Exec,
        DataIn,
        DataOut,
    }

    public sealed class SkillPortMeta
    {
        public string NodeId { get; set; }
        public SkillPortRole Role { get; set; }
        public string ParamKey { get; set; }
        public string ParamType { get; set; }
    }
}
