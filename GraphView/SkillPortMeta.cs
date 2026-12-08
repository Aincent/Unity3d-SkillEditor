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

        /// <summary>exec 出口名（只有 8002 循环的 body / done 有值）。</summary>
        public string ExecPort { get; set; }

        /// <summary>Return 引脚所在节点的全部输出（连线时按目标输入的类型挑一个）。</summary>
        public System.Collections.Generic.IReadOnlyList<ActionOutputSpec> Outputs { get; set; }
    }
}
