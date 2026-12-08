using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SkillEditor.Data;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    [Serializable]
    internal sealed class SkillGraphCopyPayload
    {
        public List<SkillNode> Nodes = new List<SkillNode>();
        public List<SkillEdge> Edges = new List<SkillEdge>();
    }

    internal static class SkillGraphCopyPaste
    {
        private const float PasteOffset = 40f;

        public static string SerializeSelection(SkillGraphView graphView, IEnumerable<GraphElement> elements)
        {
            if (graphView == null || elements == null)
            {
                return string.Empty;
            }

            var selectedNodes = elements.OfType<SkillNodeView>().ToList();
            if (selectedNodes.Count == 0)
            {
                return string.Empty;
            }

            var idSet = new HashSet<string>(selectedNodes.Select(n => n.Model.Id));
            var payload = new SkillGraphCopyPayload
            {
                Nodes = selectedNodes.Select(n => CloneNode(n.Model)).ToList(),
                Edges = graphView.PresenterGraph.Edges
                    .Where(e => idSet.Contains(e.FromId) && idSet.Contains(e.ToId))
                    .Select(CloneEdge)
                    .ToList(),
            };

            return JsonConvert.SerializeObject(payload);
        }

        public static void Paste(
            SkillGraphView graphView,
            string data,
            Vector2? graphLocalPosition = null)
        {
            if (graphView == null || string.IsNullOrEmpty(data))
            {
                return;
            }

            SkillGraphCopyPayload payload;
            try
            {
                payload = JsonConvert.DeserializeObject<SkillGraphCopyPayload>(data);
            }
            catch
            {
                return;
            }

            if (payload?.Nodes == null || payload.Nodes.Count == 0)
            {
                return;
            }

            graphView.Presenter.RecordUndoSnapshot();

            var spawn = graphLocalPosition ?? graphView.GetContentLocalMousePosition();
            var minX = payload.Nodes.Min(n => n.X);
            var minY = payload.Nodes.Min(n => n.Y);
            var offsetX = spawn.x - minX;
            var offsetY = spawn.y - minY;
            if (Mathf.Approximately(offsetX, 0f) && Mathf.Approximately(offsetY, 0f))
            {
                offsetX = PasteOffset;
                offsetY = PasteOffset;
            }

            var idMap = new Dictionary<string, string>();
            graphView.SetRebuilding(true);
            graphView.ClearSelection();

            foreach (var source in payload.Nodes)
            {
                var newModel = graphView.Presenter.AddNode(
                    source.ActionType,
                    source.X + offsetX,
                    source.Y + offsetY);
                newModel.Params = source.Params != null
                    ? new Dictionary<string, object>(source.Params)
                    : new Dictionary<string, object>();

                graphView.Presenter.Catalog.TryGetValue(source.ActionType, out var def);
                var view = SkillNodeView.Create(newModel, def, graphView);
                view.SetPosition(new Rect(newModel.X, newModel.Y, 220, 120));
                view.RegisterCallback<GeometryChangedEvent>(_ => graphView.SyncNodePositionPublic(view));
                graphView.AddElement(view);
                graphView.AddToSelection(view);
                idMap[source.Id] = newModel.Id;
            }

            foreach (var edge in payload.Edges ?? new List<SkillEdge>())
            {
                if (!idMap.TryGetValue(edge.FromId, out var fromId)
                    || !idMap.TryGetValue(edge.ToId, out var toId))
                {
                    continue;
                }

                var mapped = CloneEdge(edge);
                mapped.FromId = fromId;
                mapped.ToId = toId;
                // 画面上能连出来的边才进模型（连不出来 = 目标没有这个引脚）。
                if (graphView.ConnectModelEdge(mapped)
                    && graphView.PresenterGraph != null
                    && !graphView.PresenterGraph.Edges.Contains(mapped))
                {
                    graphView.PresenterGraph.Edges.Add(mapped);
                }
            }

            graphView.SetRebuilding(false);
            graphView.RefreshExecEdgeOrdersPublic();
            graphView.RefreshAllPortVisibility();
            graphView.RefreshAllParamLabels();
            graphView.NotifyGraphChangedPublic();
        }

        private static SkillNode CloneNode(SkillNode source)
        {
            return new SkillNode
            {
                Id = source.Id,
                ActionType = source.ActionType,
                X = source.X,
                Y = source.Y,
                Params = source.Params != null
                    ? new Dictionary<string, object>(source.Params)
                    : new Dictionary<string, object>(),
            };
        }

        private static SkillEdge CloneEdge(SkillEdge source)
        {
            return new SkillEdge
            {
                FromId = source.FromId,
                ToId = source.ToId,
                EdgeKind = source.EdgeKind,
                ToParam = source.ToParam,
                SourceParam = source.SourceParam,
                Port = source.Port,
            };
        }
    }
}
