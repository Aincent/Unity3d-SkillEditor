using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SkillEditor.Data
{
    /// <summary>
    /// 本地粗略模拟（Run 按钮）：只算数值 / 逻辑 / 条件和几个效果节点的近似输出，没有战斗房间、单位和实体。
    /// 实体、列表、选目标、变量、循环等节点这里不模拟（见 IsSimulated）；真实行为以服务端试跑为准
    /// （combat_mgr graph_sandbox.lua / tools/run_graph_cases.lua）。
    /// </summary>
    public static class SkillNodeSimulator
    {
        private static readonly HashSet<string> CtxAttributes = new HashSet<string>(StringComparer.Ordinal)
        {
            "tick_count", "step_index", "skill_id", "skill_level", "prev_value",
        };

        public static Dictionary<string, object> RunNode(
            SkillNode node,
            Dictionary<string, object> mergedParams,
            SkillGraphExecutor.RuntimeContext ctx,
            Dictionary<int, ActionDefinition> catalog)
        {
            if (node == null)
            {
                return new Dictionary<string, object>();
            }

            catalog.TryGetValue(node.ActionType, out var def);
            Dictionary<string, object> raw;
            if (IsPureComputeType(node.ActionType, def))
            {
                raw = ComputePureNode(node.ActionType, mergedParams, ctx, node.Id);
            }
            else
            {
                raw = ComputeEffectNode(node.ActionType, mergedParams, ctx, node.Id);
            }

            return NodePayloadNormalizer.ToCachePayload(raw);
        }

        /// <summary>本地能模拟的节点；其余节点 Run 时只记一行「未模拟」，不产生输出。</summary>
        public static bool IsSimulated(int actionType)
        {
            return actionType is >= 1100 and <= 1102
                   or >= 2001 and <= 2012
                   or >= 7000 and <= 7002
                   or 7010 or 7011 or 7020 or 7030
                   or >= 7040 and <= 7043
                   or >= 7100 and <= 7107
                   or >= 7200 and <= 7203
                   or 8000 or 8001
                   or >= 9000 and <= 9002;
        }

        private static bool IsPureComputeType(int actionType, ActionDefinition def)
        {
            if (def?.ExecKind != null)
            {
                return def.IsPure;
            }

            if (def?.CategoryPath != null && def.CategoryPath.Count > 0)
            {
                var root = def.CategoryPath[0];
                if (root is "ValueNode" or "Math" or "Condition" or "Branch" or "VFX Point")
                {
                    return true;
                }
            }

            return actionType is >= 7000 and <= 7030
                   or >= 7100 and <= 7104
                   or >= 1100 and <= 1102
                   or >= 8000 and <= 8001
                   or >= 9000 and <= 9002;
        }

        private static Dictionary<string, object> ComputePureNode(
            int actionType,
            Dictionary<string, object> p,
            SkillGraphExecutor.RuntimeContext ctx,
            string nodeId)
        {
            switch (actionType)
            {
                case 7000:
                {
                    var value = SafeNumber(Get(p, "value"), 0);
                    return new Dictionary<string, object> { { "result", value } };
                }
                case 7001:
                    return new Dictionary<string, object> { { "result", SafeBool(Get(p, "value")) } };
                case 7002:
                    return new Dictionary<string, object>
                    {
                        { "result", Convert.ToString(Get(p, "value") ?? string.Empty) },
                    };
                case 7010:
                    return new Dictionary<string, object>
                    {
                        { "result", ReadEntityAttr(p, ctx) },
                    };
                case 7011:
                    return new Dictionary<string, object>
                    {
                        { "result", Math.Floor(SafeNumber(ReadEntityAttr(p, ctx), 0)) },
                    };
                case 7040:
                    return new Dictionary<string, object> { { "result", SafeInt(ctx.SkillId, 0) } };
                case 7041:
                    return new Dictionary<string, object> { { "result", ctx.SkillLevel } };
                case 7042:
                    return new Dictionary<string, object> { { "result", ctx.StepIndex } };
                case 7043:
                    return new Dictionary<string, object> { { "result", ctx.Prev } };
                case 7105:
                    return new Dictionary<string, object>
                    {
                        { "result", Math.Min(SafeNumber(Get(p, "a"), 0), SafeNumber(Get(p, "b"), 0)) },
                    };
                case 7106:
                    return new Dictionary<string, object>
                    {
                        { "result", Math.Max(SafeNumber(Get(p, "a"), 0), SafeNumber(Get(p, "b"), 0)) },
                    };
                case 7107:
                    return new Dictionary<string, object> { { "result", CompareValue(p) } };
                case 7200:
                    return new Dictionary<string, object>
                    {
                        { "result", SafeBool(Get(p, "a")) && SafeBool(Get(p, "b")) },
                    };
                case 7201:
                    return new Dictionary<string, object>
                    {
                        { "result", SafeBool(Get(p, "a")) || SafeBool(Get(p, "b")) },
                    };
                case 7202:
                    return new Dictionary<string, object> { { "result", !SafeBool(Get(p, "x")) } };
                case 7203:
                {
                    // 条件选择：cond 为真取 a，否则取 b（不限类型，原样选出）；选中的那一支没有值时输出 0（同服务端）。
                    var picked = Get(p, SafeBool(Get(p, "cond")) ? "a" : "b");
                    return new Dictionary<string, object> { { "result", picked ?? 0 } };
                }
                case 7020:
                    return new Dictionary<string, object>
                    {
                        { "result", ReadConfigAttr(p, ctx) },
                    };
                case 7030:
                    return new Dictionary<string, object>
                    {
                        { "result", RandomInt(p, nodeId, ctx) },
                    };
                case 7100:
                    return new Dictionary<string, object>
                    {
                        { "result", SafeNumber(Get(p, "a"), 0) + SafeNumber(Get(p, "b"), 0) },
                    };
                case 7101:
                    return new Dictionary<string, object>
                    {
                        { "result", SafeNumber(Get(p, "a"), 0) - SafeNumber(Get(p, "b"), 0) },
                    };
                case 7102:
                    return new Dictionary<string, object>
                    {
                        { "result", SafeNumber(Get(p, "a"), 0) * SafeNumber(Get(p, "b"), 0) },
                    };
                case 7103:
                {
                    var a = SafeNumber(Get(p, "a"), 0);
                    var b = SafeNumber(Get(p, "b"), 1);
                    if (Math.Abs(b) < 1e-12)
                    {
                        b = 1;
                    }

                    return new Dictionary<string, object> { { "result", Math.Floor(a / b) } };
                }
                case 7104:
                    return new Dictionary<string, object> { { "result", ClampValue(p) } };
                case 1100:
                {
                    var ok = CompareValue(p);
                    return new Dictionary<string, object> { { "result", ok }, { "value", ok } };
                }
                case 1101:
                {
                    var statusId = SafeInt(Get(p, "status_id"), 0);
                    var ok = statusId > 0;
                    return new Dictionary<string, object> { { "result", ok }, { "value", ok } };
                }
                case 1102:
                {
                    var percent = SafeNumber(Get(p, "percent"), 0.5);
                    if (percent > 1)
                    {
                        percent /= 100.0;
                    }

                    var attrs = ResolveConditionAttrs(p, ctx);
                    var maxHp = SafeNumber(attrs.TryGetValue("max_hp", out var mh) ? mh : null, 1);
                    var hp = SafeNumber(attrs.TryGetValue("hp", out var h) ? h : null, 0);
                    var ok = maxHp > 0 && hp / maxHp <= percent;
                    return new Dictionary<string, object> { { "result", ok }, { "value", ok } };
                }
                case 8000:
                {
                    var ok = SafeBool(Get(p, "condition"));
                    return new Dictionary<string, object> { { "result", ok }, { "value", ok } };
                }
                case 8001:
                    return new Dictionary<string, object>
                    {
                        { "completed", true },
                        { "result", true },
                        { "value", true },
                    };
                case 9000:
                    return new Dictionary<string, object>
                    {
                        { "played", true },
                        { "effect_id", SafeInt(Get(p, "effect_id"), 0) },
                    };
                case 9001:
                    return new Dictionary<string, object>
                    {
                        { "played", true },
                        { "sound_id", SafeInt(Get(p, "sound_id"), 0) },
                    };
                case 9002:
                    return new Dictionary<string, object>
                    {
                        { "played", true },
                        { "animation_id", SafeInt(Get(p, "animation_id"), 0) },
                    };
            }

            return new Dictionary<string, object>();
        }

        private static Dictionary<string, object> ComputeEffectNode(
            int actionType,
            Dictionary<string, object> p,
            SkillGraphExecutor.RuntimeContext ctx,
            string nodeId)
        {
            switch (actionType)
            {
                case 2001:
                {
                    var value = Math.Max(0, SafeInt(Get(p, "value"), 0));
                    return new Dictionary<string, object>
                    {
                        { "damage_value", value },
                        { "critical", false },
                        { "killed", false },
                        { "result", value },
                    };
                }
                case 2002:
                {
                    var value = Math.Max(0, SafeInt(Get(p, "value"), 0));
                    return new Dictionary<string, object>
                    {
                        { "heal_value", value },
                        { "over_heal", 0 },
                        { "result", value },
                    };
                }
                case 2003:
                {
                    var stack = SafeInt(Get(p, "stack"), 1);
                    var chance = SafeInt(Get(p, "chance"), 100);
                    var statusId = SafeInt(Get(p, "status_id"), 0);
                    var applied = statusId > 0;
                    if (applied && chance < 100)
                    {
                        var rng = CreateRng(ctx.Seed, nodeId);
                        applied = rng.Next(1, 101) <= chance;
                    }

                    return new Dictionary<string, object>
                    {
                        { "status_applied", applied },
                        { "status_id", statusId },
                        { "stack", stack },
                        { "duration", SafeInt(Get(p, "duration"), 0) },
                        { "result", applied ? stack : 0 },
                        { "reason", applied ? null : "rate_miss" },
                    };
                }
                case 2004:
                    return new Dictionary<string, object>
                    {
                        { "removed", false },
                        { "removed_count", 0 },
                        { "removed_status_list", new List<object>() },
                    };
                case 2005:
                    return new Dictionary<string, object>
                    {
                        { "control_applied", true },
                        { "control_type", SafeInt(Get(p, "control_type"), 1) },
                        { "duration", SafeNumber(Get(p, "duration"), 2) },
                    };
                case 2006:
                {
                    var shield = SafeInt(Get(p, "value"), 0);
                    return new Dictionary<string, object>
                    {
                        { "shield_value", shield },
                        { "shield_id", SafeInt(Get(p, "shield_id"), 1) },
                        { "result", shield },
                    };
                }
                case 2007:
                {
                    var delta = SafeNumber(Get(p, "value"), 0);
                    return new Dictionary<string, object>
                    {
                        { "attribute", Convert.ToString(Get(p, "attribute") ?? "atk") },
                        { "change_value", delta },
                        { "result", delta },
                    };
                }
                case 2008:
                {
                    var delta = SafeNumber(Get(p, "value"), 0);
                    return new Dictionary<string, object>
                    {
                        { "resource_type", SafeInt(Get(p, "resource"), 3) },
                        { "change_value", delta },
                        { "current_value", 0 },
                    };
                }
                case 2009:
                    return new Dictionary<string, object>
                    {
                        { "skill_id", SafeInt(Get(p, "skill_id"), 0) },
                        { "skill_cast", false },
                    };
                case 2010:
                    return new Dictionary<string, object>
                    {
                        { "unit_id", SafeInt(Get(p, "unit_id"), 0) },
                        { "duration", SafeInt(Get(p, "duration"), 0) },
                        { "summoned", false },
                    };
                case 2011:
                    return new Dictionary<string, object>
                    {
                        { "move_success", true },
                        { "distance", SafeNumber(Get(p, "distance"), 0) },
                    };
                case 2012:
                {
                    var percent = SafeNumber(Get(p, "hp_percent"), 0.3);
                    return new Dictionary<string, object>
                    {
                        { "revive_success", true },
                        { "hp_value", percent },
                    };
                }
            }

            return new Dictionary<string, object>();
        }

        private static object ClampValue(Dictionary<string, object> p)
        {
            // 服务端端口名是 x（旧图里叫 value）。
            var x = SafeNumber(Get(p, "x") ?? Get(p, "value"), 0);
            var lo = SafeNumber(Get(p, "min"), 0);
            var hi = SafeNumber(Get(p, "max"), 1);
            if (lo > hi)
            {
                var tmp = lo;
                lo = hi;
                hi = tmp;
            }

            return Math.Max(lo, Math.Min(hi, x));
        }

        private static object CompareValue(Dictionary<string, object> p)
        {
            var a = SafeNumber(Get(p, "a"), 0);
            var b = SafeNumber(Get(p, "b"), 0);
            var op = SafeInt(Get(p, "op"), 0);
            switch (op)
            {
                case 0: return Math.Abs(a - b) < 1e-12;
                case 1: return Math.Abs(a - b) >= 1e-12;
                case 2: return a < b;
                case 3: return a <= b;
                case 4: return a > b;
                case 5: return a >= b;
            }

            return false;
        }

        private static object RandomInt(Dictionary<string, object> p, string nodeId, SkillGraphExecutor.RuntimeContext ctx)
        {
            var rng = CreateRng(ctx.Seed, nodeId);
            var a = SafeInt(Get(p, "min"), 0);
            var b = SafeInt(Get(p, "max"), 0);
            if (a > b)
            {
                var tmp = a;
                a = b;
                b = tmp;
            }

            return rng.Next(a, b + 1);
        }

        private static Random CreateRng(int seed, string nodeId)
        {
            using (var md5 = MD5.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(seed + ":" + nodeId);
                var hash = md5.ComputeHash(bytes);
                var mix = BitConverter.ToInt32(hash, 0);
                return new Random(seed ^ mix);
            }
        }

        private static object ReadEntityAttr(Dictionary<string, object> p, SkillGraphExecutor.RuntimeContext ctx)
        {
            var attr = Convert.ToString(Get(p, "attribute") ?? Get(p, "attr") ?? string.Empty).Trim();
            if (CtxAttributes.Contains(attr))
            {
                return attr switch
                {
                    "tick_count" => ctx.TickCount,
                    "step_index" => ctx.StepIndex,
                    "skill_id" => SafeInt(ctx.SkillId, 0),
                    "skill_level" => ctx.SkillLevel,
                    "prev_value" => SafeNumber(ctx.Prev, 0),
                    _ => 0,
                };
            }

            var attrs = ResolveSourceAttrs(p, ctx);
            attrs.TryGetValue(attr, out var raw);
            return SafeNumber(raw, 0);
        }

        private static Dictionary<string, object> ResolveSourceAttrs(
            Dictionary<string, object> p,
            SkillGraphExecutor.RuntimeContext ctx)
        {
            var rawEntity = Get(p, "entity");
            if (Equals(rawEntity, 1) || Equals(rawEntity, "1"))
            {
                return ctx.TargetAttrs;
            }

            return ctx.CasterAttrs;
        }

        private static Dictionary<string, object> ResolveConditionAttrs(
            Dictionary<string, object> p,
            SkillGraphExecutor.RuntimeContext ctx)
        {
            var rawTarget = Get(p, "target");
            if (Equals(rawTarget, 1) || Equals(rawTarget, "1"))
            {
                return ctx.TargetAttrs;
            }

            return ctx.CasterAttrs;
        }

        private static object ReadConfigAttr(Dictionary<string, object> p, SkillGraphExecutor.RuntimeContext ctx)
        {
            var table = Convert.ToString(Get(p, "table") ?? string.Empty).Trim();
            var row = Convert.ToString(Get(p, "row") ?? string.Empty).Trim();
            var field = Convert.ToString(Get(p, "field") ?? string.Empty).Trim();
            ctx.Config.TryGetValue(table, out var tableObj);
            object rowObj = null;
            if (tableObj is Dictionary<string, object> tableDict)
            {
                tableDict.TryGetValue(row, out rowObj);
                if (rowObj == null && int.TryParse(row, out var rowInt))
                {
                    tableDict.TryGetValue(rowInt.ToString(), out rowObj);
                }
            }

            object raw = null;
            if (rowObj is Dictionary<string, object> rowDict)
            {
                rowDict.TryGetValue(field, out raw);
            }

            return SafeNumber(raw, 0);
        }

        private static object Get(Dictionary<string, object> dict, string key)
        {
            return dict != null && dict.TryGetValue(key, out var value) ? value : null;
        }

        private static int SafeInt(object value, int defaultValue)
        {
            if (value is bool b) return b ? 1 : 0;
            if (value is int i) return i;
            if (value is long l) return (int)l;
            if (value is float f) return (int)f;
            if (value is double d) return (int)d;
            if (value != null && int.TryParse(Convert.ToString(value).Trim(), out var parsed)) return parsed;
            return defaultValue;
        }

        private static double SafeNumber(object value, double defaultValue)
        {
            if (value is bool b) return b ? 1 : 0;
            if (value is int i) return i;
            if (value is float f) return f;
            if (value is double d) return d;
            if (value != null && double.TryParse(Convert.ToString(value), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }

            return defaultValue;
        }

        private static bool SafeBool(object value)
        {
            if (value is bool b) return b;
            if (value == null) return false;
            if (value is int or long or float or double) return Convert.ToDouble(value) != 0;
            var text = Convert.ToString(value).Trim().ToLowerInvariant();
            return text is "1" or "true" or "yes" or "y" or "on";
        }
    }
}
