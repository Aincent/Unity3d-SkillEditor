using System.Collections.Generic;
using SkillEditor.Data;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    internal static class SkillDataEdgeLabelHelper
    {
        private const string LabelClass = "skill-data-edge-label";
        private const string DecorationKey = "skill-data-edge-label";

        public static void Refresh(
            SkillGraph graph,
            IEnumerable<Edge> edges,
            IReadOnlyDictionary<int, ActionDefinition> catalog)
        {
            foreach (var edge in edges)
            {
                if (edge.userData is SkillEdge model && model.EdgeKind == SkillEdgeKind.Data)
                {
                    ApplyLabel(edge, model, graph, catalog);
                }
                else
                {
                    RemoveLabel(edge);
                }
            }
        }

        public static void RefreshPositionsForNode(IEnumerable<Edge> edges, string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId) || edges == null)
            {
                return;
            }

            foreach (var edge in edges)
            {
                if (edge.userData is not SkillEdge model || model.EdgeKind != SkillEdgeKind.Data)
                {
                    continue;
                }

                if (model.FromId != nodeId && model.ToId != nodeId)
                {
                    continue;
                }

                var label = edge.Q<Label>(LabelClass);
                if (label != null)
                {
                    UpdateLabelPosition(edge, label);
                }
            }
        }

        private static void ApplyLabel(
            Edge edge,
            SkillEdge model,
            SkillGraph graph,
            IReadOnlyDictionary<int, ActionDefinition> catalog)
        {
            var outKey = ResolveOutKey(model, graph, catalog);
            var inKey = string.IsNullOrEmpty(model.ToParam) ? "?" : model.ToParam;
            var labelText = $"{outKey} → {inKey}";

            var label = edge.Q<Label>(LabelClass);
            if (label == null)
            {
                label = new Label
                {
                    name = LabelClass,
                    pickingMode = PickingMode.Ignore,
                };
                label.AddToClassList(LabelClass);
                label.style.position = Position.Absolute;
                label.style.unityTextAlign = TextAnchor.MiddleCenter;
                label.style.fontSize = 9;
                label.style.color = new StyleColor(new Color(0.04f, 0.08f, 0.02f));
                label.style.backgroundColor = new StyleColor(new Color(0.64f, 0.9f, 0.21f, 0.92f));
                label.style.borderTopLeftRadius = 4;
                label.style.borderTopRightRadius = 4;
                label.style.borderBottomLeftRadius = 4;
                label.style.borderBottomRightRadius = 4;
                label.style.paddingLeft = 4;
                label.style.paddingRight = 4;
                label.style.paddingTop = 1;
                label.style.paddingBottom = 1;
                edge.Add(label);
            }

            label.text = labelText;
            label.style.display = DisplayStyle.Flex;

            SkillEdgeDecorationPositioner.BindEdgeGeometry(
                edge,
                DecorationKey,
                () => UpdateLabelPosition(edge, label));

            UpdateLabelPosition(edge, label);
            SkillEdgeDecorationPositioner.SchedulePositionRetries(edge, () => UpdateLabelPosition(edge, label));
        }

        private static string ResolveOutKey(
            SkillEdge model,
            SkillGraph graph,
            IReadOnlyDictionary<int, ActionDefinition> catalog)
        {
            if (!string.IsNullOrEmpty(model.SourceParam))
            {
                return model.SourceParam;
            }

            if (graph?.Nodes != null
                && graph.Nodes.TryGetValue(model.FromId, out var fromNode)
                && catalog != null
                && catalog.TryGetValue(fromNode.ActionType, out var def))
            {
                return ActionOutputRegistry.GetDefaultOutputKey(def);
            }

            return "?";
        }

        private static void UpdateLabelPosition(Edge edge, Label label)
        {
            if (edge?.edgeControl == null || label == null)
            {
                return;
            }

            if (!SkillEdgeDecorationPositioner.HasValidEdgePath(edge))
            {
                return;
            }

            var control = edge.edgeControl;
            var center = (control.from + control.to) * 0.5f;
            var width = label.layout.width > 0f
                ? label.layout.width
                : label.MeasureTextSize(
                    label.text,
                    0,
                    VisualElement.MeasureMode.Undefined,
                    0,
                    VisualElement.MeasureMode.Undefined).x;
            var height = label.layout.height > 0f ? label.layout.height : 14f;
            label.style.left = center.x - width * 0.5f;
            label.style.top = center.y - height * 0.5f;
        }

        private static void RemoveLabel(Edge edge)
        {
            edge?.Q<Label>(LabelClass)?.RemoveFromHierarchy();
        }
    }
}
