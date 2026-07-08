using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using SkillEditor.Data;

namespace SkillEditor.GraphView
{
    public enum NodeValidationSeverity
    {
        None,
        Warning,
        Error,
    }

    public static class SkillValidationParser
    {
        private static readonly Regex NodePrefixRegex = new Regex(
            @"^([A-Za-z0-9_]+):",
            RegexOptions.Compiled);

        public static Dictionary<string, NodeValidationSeverity> BuildNodeSeverityMap(ValidationResult result)
        {
            var map = new Dictionary<string, NodeValidationSeverity>();
            if (result == null)
            {
                return map;
            }

            foreach (var warning in result.Warnings)
            {
                ApplyIssue(map, warning, NodeValidationSeverity.Warning);
            }

            foreach (var error in result.Errors)
            {
                ApplyIssue(map, error, NodeValidationSeverity.Error);
            }

            return map;
        }

        private static readonly Regex NodeIdRegex = new Regex(
            @"\bn_[0-9a-f]{8}\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string TryExtractNodeId(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return null;
            }

            var match = NodePrefixRegex.Match(message);
            if (match.Success)
            {
                return match.Groups[1].Value;
            }

            var inline = NodeIdRegex.Match(message);
            return inline.Success ? inline.Value : null;
        }

        private static void ApplyIssue(
            Dictionary<string, NodeValidationSeverity> map,
            string message,
            NodeValidationSeverity severity)
        {
            var nodeId = TryExtractNodeId(message);
            if (string.IsNullOrEmpty(nodeId))
            {
                return;
            }

            if (!map.TryGetValue(nodeId, out var existing) || severity > existing)
            {
                map[nodeId] = severity;
            }
        }
    }
}
