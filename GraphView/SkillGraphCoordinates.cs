using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    internal static class SkillGraphCoordinates
    {
        private static Vector2 DefaultPosition() => new Vector2(120f, 120f);

        public static Vector2 ScreenToContentLocal(
            UnityEditor.Experimental.GraphView.GraphView graphView,
            Vector2 screenPosition)
        {
            var container = graphView?.contentViewContainer;
            var root = graphView?.panel?.visualTree;
            if (container == null || root == null)
            {
                return DefaultPosition();
            }

            var panelPosition = screenPosition - (Vector2)root.worldBound.position;
            return container.WorldToLocal(panelPosition);
        }

        public static Vector2 PanelToContentLocal(
            UnityEditor.Experimental.GraphView.GraphView graphView,
            Vector2 panelPosition)
        {
            var container = graphView?.contentViewContainer;
            if (container == null)
            {
                return DefaultPosition();
            }

            return container.WorldToLocal(panelPosition);
        }

        public static Vector2 PanelToScreen(IPanel panel, Vector2 panelPosition)
        {
            var root = panel?.visualTree;
            if (root == null)
            {
                return panelPosition;
            }

            return (Vector2)root.worldBound.position + panelPosition;
        }
    }
}
