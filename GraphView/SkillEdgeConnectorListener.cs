using System.Collections.Generic;
using UnityEditor.Experimental.GraphView;
using UnityEngine;

namespace SkillEditor.GraphView
{
    public sealed class SkillEdgeConnectorListener : IEdgeConnectorListener
    {
        private readonly SkillGraphView _graphView;

        public SkillEdgeConnectorListener(SkillGraphView graphView)
        {
            _graphView = graphView;
        }

        public void OnDropOutsidePort(Edge edge, Vector2 position)
        {
            Port draggedPort = null;
            if (edge?.output != null)
            {
                draggedPort = edge.output;
            }
            else if (edge?.input != null)
            {
                draggedPort = edge.input;
            }

            _graphView.OpenPinSpawnSearch(draggedPort, position);
        }

        public void OnDrop(UnityEditor.Experimental.GraphView.GraphView graphView, Edge edge)
        {
            if (edge?.input == null || edge?.output == null)
            {
                return;
            }

            var edgesToCreate = new List<Edge> { edge };
            if (graphView.graphViewChanged != null)
            {
                var change = graphView.graphViewChanged(new GraphViewChange { edgesToCreate = edgesToCreate });
                if (change.edgesToCreate != null)
                {
                    foreach (var created in change.edgesToCreate)
                    {
                        graphView.AddElement(created);
                    }
                }
            }
            else
            {
                graphView.AddElement(edge);
            }
        }
    }
}
