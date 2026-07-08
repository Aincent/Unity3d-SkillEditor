using Newtonsoft.Json;
using SkillEditor.Data;

namespace SkillEditor.GraphView
{
    internal static class SkillGraphCloner
    {
        public static SkillGraph Clone(SkillGraph source)
        {
            if (source == null)
            {
                return new SkillGraph();
            }

            var json = JsonConvert.SerializeObject(source);
            return JsonConvert.DeserializeObject<SkillGraph>(json) ?? new SkillGraph();
        }
    }
}
