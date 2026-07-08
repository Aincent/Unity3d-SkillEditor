using System;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    internal static class SkillEdgeDecorationPositioner
    {
        private const string EdgeBoundSuffix = "-geometry-bound";

        public static void BindEdgeGeometry(Edge edge, string decorationKey, Action updatePosition)
        {
            if (edge == null || updatePosition == null)
            {
                return;
            }

            var boundClass = decorationKey + EdgeBoundSuffix;
            if (!edge.ClassListContains(boundClass))
            {
                edge.AddToClassList(boundClass);
                edge.RegisterCallback<GeometryChangedEvent>(_ => updatePosition());
            }
        }

        public static void SchedulePositionRetries(Edge edge, Action updatePosition, int retriesLeft = 8)
        {
            if (edge == null || updatePosition == null || retriesLeft <= 0)
            {
                return;
            }

            edge.schedule.Execute(() =>
            {
                updatePosition();
                if (!HasValidEdgePath(edge) && retriesLeft > 1)
                {
                    SchedulePositionRetries(edge, updatePosition, retriesLeft - 1);
                }
            });
        }

        public static bool HasValidEdgePath(Edge edge)
        {
            if (edge?.edgeControl == null)
            {
                return false;
            }

            var from = edge.edgeControl.from;
            var to = edge.edgeControl.to;
            return !(from == Vector2.zero && to == Vector2.zero);
        }
    }
}
