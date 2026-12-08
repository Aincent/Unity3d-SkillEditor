using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace SkillEditor.Data
{
    /// <summary>
    /// 把当前技能图导出成服务端的技能图用例（Lua，格式见 combat_mgr/graph_case.lua）。
    /// 用例 = 一次试跑（graph_sandbox.lua）+ 期望；导出的期望只有「编译零告警」，
    /// 放进 service/combat_mgr/graph_cases/ 后按需补 nodes / facts / units 期望：
    ///   cd service/combat_mgr &amp;&amp; lua tools/run_graph_cases.lua graph_cases/xxx.lua -v
    /// </summary>
    public static class SkillCaseExporter
    {
        private static readonly HashSet<string> LuaKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "and", "break", "do", "else", "elseif", "end", "false", "for", "function", "goto", "if", "in",
            "local", "nil", "not", "or", "repeat", "return", "then", "true", "until", "while",
        };

        public static string ToLuaCase(SkillGraph graph, string caseName = null)
        {
            var dto = SkillSerializer.GraphToDto(graph, includeLayout: false);
            var skillId = string.IsNullOrEmpty(graph?.SkillId) ? "draft" : graph.SkillId;
            var sb = new StringBuilder();
            sb.AppendLine("-- 由技能编辑器导出的技能图用例（格式见 graph_case.lua）。");
            sb.AppendLine("-- 运行：cd service/combat_mgr && lua tools/run_graph_cases.lua <本文件> -v");
            sb.AppendLine("-- 单位 uuid：我方第 i 个 = 100 + i（第 1 个是施法者），敌方第 i 个 = 200 + i（第 1 个是目标）。");
            sb.AppendLine("return {");
            sb.AppendLine("    {");
            sb.AppendLine("        name = " + Quote(caseName ?? (skillId + " 编辑器草稿")) + ",");
            sb.AppendLine("        graph = {");
            sb.AppendLine("            id = " + Quote(skillId) + ",");

            sb.AppendLine("            nodes = {");
            foreach (var node in dto.Nodes)
            {
                sb.Append("                { id = ").Append(Quote(node.Id))
                    .Append(", actionType = ").Append(node.ActionType.ToString(CultureInfo.InvariantCulture));
                if (node.Params != null && node.Params.Count > 0)
                {
                    sb.Append(", params = ").Append(ToLua(node.Params));
                }

                sb.AppendLine(" },");
            }

            sb.AppendLine("            },");

            sb.AppendLine("            exec = {");
            foreach (var edge in dto.Exec)
            {
                sb.Append("                { from = ").Append(Quote(edge.From)).Append(", to = ").Append(Quote(edge.To));
                if (!string.IsNullOrEmpty(edge.Port))
                {
                    sb.Append(", port = ").Append(Quote(edge.Port));
                }

                sb.AppendLine(" },");
            }

            sb.AppendLine("            },");

            sb.AppendLine("            data = {");
            foreach (var edge in dto.Data)
            {
                sb.Append("                { from = ").Append(Quote(edge.From))
                    .Append(", out = ").Append(Quote(edge.Out))
                    .Append(", to = ").Append(Quote(edge.To))
                    .Append(", [\"in\"] = ").Append(Quote(edge.In))
                    .AppendLine(" },");
            }

            sb.AppendLine("            },");
            sb.AppendLine("        },");
            sb.AppendLine("        seed = 1,");
            sb.AppendLine("        -- allies = { { hp = 10000, atk = 100 } },   -- 第 1 个是施法者");
            sb.AppendLine("        -- enemies = { { hp = 10000 } },              -- 第 1 个是目标");
            sb.AppendLine("        -- event = { entity = \"caster\", source = \"target\", damage = 100 },   -- 被动图的触发事件");
            sb.AppendLine("        expect = {");
            sb.AppendLine("            warnings = 0,");
            sb.AppendLine("            -- nodes = { [\"节点 id\"] = { status = \"ok\", output = { result = 1 } } },");
            sb.AppendLine("        },");
            sb.AppendLine("    },");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public static string ToLua(object value)
        {
            switch (value)
            {
                case null:
                    return "nil";
                case bool b:
                    return b ? "true" : "false";
                case string s:
                    return Quote(s);
                case JValue jv:
                    return ToLua(jv.Value);
                case JObject obj:
                    return TableOf(obj.Properties().Select(p => new KeyValuePair<string, object>(p.Name, p.Value)));
                case JArray arr:
                    return ListOf(arr);
                case IDictionary<string, object> dict:
                    return TableOf(dict);
                case IDictionary raw:
                    return TableOf(raw.Keys.Cast<object>()
                        .Select(k => new KeyValuePair<string, object>(Convert.ToString(k), raw[k])));
                case IEnumerable list:
                    return ListOf(list);
                case float or double or decimal:
                    return FormatNumber(Convert.ToDouble(value, CultureInfo.InvariantCulture));
                case IFormattable number:
                    return number.ToString(null, CultureInfo.InvariantCulture);
                default:
                    return Quote(Convert.ToString(value));
            }
        }

        private static string FormatNumber(double number)
        {
            if (Math.Abs(number - Math.Round(number)) < 1e-9 && Math.Abs(number) < 1e15)
            {
                return ((long)Math.Round(number)).ToString(CultureInfo.InvariantCulture);
            }

            return number.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string TableOf(IEnumerable<KeyValuePair<string, object>> pairs)
        {
            var parts = new List<string>();
            foreach (var pair in pairs)
            {
                if (pair.Value == null || (pair.Value is JValue jv && jv.Value == null))
                {
                    continue;
                }

                parts.Add(Key(pair.Key) + " = " + ToLua(pair.Value));
            }

            return parts.Count == 0 ? "{}" : "{ " + string.Join(", ", parts) + " }";
        }

        private static string ListOf(IEnumerable items)
        {
            var parts = new List<string>();
            foreach (var item in items)
            {
                parts.Add(ToLua(item));
            }

            return parts.Count == 0 ? "{}" : "{ " + string.Join(", ", parts) + " }";
        }

        private static string Key(string key)
        {
            var simple = !string.IsNullOrEmpty(key)
                         && (char.IsLetter(key[0]) || key[0] == '_')
                         && key.All(ch => ch < 128 && (char.IsLetterOrDigit(ch) || ch == '_'))
                         && !LuaKeywords.Contains(key);
            return simple ? key : "[" + Quote(key) + "]";
        }

        private static string Quote(string text)
        {
            var sb = new StringBuilder("\"");
            foreach (var ch in text ?? string.Empty)
            {
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(ch); break;
                }
            }

            return sb.Append('"').ToString();
        }
    }
}
