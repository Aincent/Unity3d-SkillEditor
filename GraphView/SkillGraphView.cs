using System;
using System.Collections.Generic;
using System.Linq;
using SkillEditor.Data;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    public sealed class SkillGraphView : UnityEditor.Experimental.GraphView.GraphView
    {
        public const string DragActionTypeKey = "SkillEditor.ActionType";

        private readonly SkillGraphPresenter _presenter;
        private readonly Dictionary<int, ActionDefinition> _catalog;
        private SkillGraphSearchProvider _searchProvider;
        private bool _isRebuilding;
        private Vector2 _panelMousePosition;
        private bool _hasPanelMousePosition;
        private readonly SkillWireDragState _wireDrag = new SkillWireDragState();
        private string _lastCopyPayload = string.Empty;
        private SkillGraph _dragStartSnapshot;

        public Vector2 PendingSpawnPosition { get; private set; } = new Vector2(120f, 120f);
        public SkillGraph PresenterGraph => _presenter.Graph;
        public SkillGraphPresenter Presenter => _presenter;
        public SkillEdgeConnectorListener EdgeConnectorListener { get; private set; }
        public SkillWireDragState WireDrag => _wireDrag;

        public event Action<SkillNodeView, Edge> SelectionContextChanged;
        public event Action GraphChanged;

        public SkillGraphView(SkillGraphPresenter presenter, Dictionary<int, ActionDefinition> catalog)
        {
            _presenter = presenter;
            _catalog = catalog;
            EdgeConnectorListener = new SkillEdgeConnectorListener(this);

            Insert(0, new GridBackground());
            AddToClassList("skill-graph-view");
            style.flexGrow = 1;
            style.backgroundColor = new StyleColor(SkillEditorStyles.Background);

            var styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(
                "Assets/Editor/SkillEditor/GraphView/SkillEditor.uss");
            if (styleSheet != null)
            {
                styleSheets.Add(styleSheet);
            }

            SetupZoom(0.35f, 2.6f);
            this.AddManipulator(new ContentDragger());
            this.AddManipulator(new SelectionDragger());
            this.AddManipulator(new RectangleSelector());

            graphViewChanged = OnGraphViewChanged;
            nodeCreationRequest = OnNodeCreationRequest;
            serializeGraphElements = SerializeSelection;
            unserializeAndPaste = UnserializeAndPaste;
            canPasteSerializedData = CanPasteSerializedData;

            RegisterCallback<MouseMoveEvent>(evt =>
            {
                _panelMousePosition = evt.mousePosition;
                _hasPanelMousePosition = true;
                OnWireDragMouseMove(evt);
            });
            RegisterCallback<MouseUpEvent>(_ => EndWireDrag());
            RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            RegisterCallback<DragPerformEvent>(OnDragPerform);
            RegisterCallback<KeyDownEvent>(OnKeyDown);
            RegisterCallback<MouseDownEvent>(OnCaptureMouseDown, TrickleDown.TrickleDown);
            RegisterCallback<MouseUpEvent>(OnCaptureMouseUp, TrickleDown.TrickleDown);
        }

        public void NotifyGraphChangedPublic() => GraphChanged?.Invoke();

        public void SyncNodePositionPublic(SkillNodeView view) => SyncNodePosition(view);

        public void RefreshExecEdgeOrdersPublic() => RefreshEdgeDecorations();

        public void RefreshEdgeDecorationsPublic() => RefreshEdgeDecorations();

        public Vector2 GetContentLocalMousePosition()
        {
            if (_hasPanelMousePosition)
            {
                return SkillGraphCoordinates.PanelToContentLocal(this, _panelMousePosition);
            }

            return SkillGraphCoordinates.PanelToContentLocal(
                this,
                new Vector2(layout.width * 0.5f, layout.height * 0.5f));
        }

        public bool IsNodeSelected(SkillNodeView nodeView)
        {
            return nodeView != null && selection.Contains(nodeView);
        }

        public void BeginWireDrag(Port port)
        {
            if (port?.userData is not SkillPortMeta meta)
            {
                return;
            }

            _wireDrag.IsActive = true;
            _wireDrag.SourceNodeId = meta.NodeId;
            _wireDrag.SourceRole = meta.Role;
            _wireDrag.SourceParamKey = meta.ParamKey;
            RefreshAllPortVisibility();
        }

        public void UpdateWireDragHover(Port port)
        {
            if (!_wireDrag.IsActive)
            {
                return;
            }

            if (port?.userData is SkillPortMeta meta)
            {
                _wireDrag.HoverNodeId = meta.NodeId;
                _wireDrag.HoverRole = meta.Role;
                _wireDrag.HoverParamKey = meta.ParamKey;
            }
            else
            {
                _wireDrag.HoverNodeId = null;
                _wireDrag.HoverParamKey = null;
            }

            RefreshAllPortVisibility();
        }

        public void EndWireDrag()
        {
            if (!_wireDrag.IsActive)
            {
                return;
            }

            _wireDrag.Clear();
            RefreshAllPortVisibility();
        }

        public void RefreshAllPortVisibility()
        {
            foreach (var nodeView in nodes.OfType<SkillNodeView>())
            {
                nodeView.RefreshPortVisibility();
            }
        }

        public void RefreshAllParamLabels()
        {
            foreach (var nodeView in nodes.OfType<SkillNodeView>())
            {
                nodeView.RefreshParamLabels();
            }
        }

        public void CreateNodeAt(int actionType, Vector2 graphLocalPosition, SkillPortMeta connectFrom = null)
        {
            _presenter.RecordUndoSnapshot();
            var model = _presenter.AddNode(actionType, graphLocalPosition.x, graphLocalPosition.y);
            _catalog.TryGetValue(actionType, out var def);
            var view = SkillNodeView.Create(model, def, this);
            view.SetPosition(new Rect(model.X, model.Y, 220, 120));
            view.RegisterCallback<GeometryChangedEvent>(_ => SyncNodePosition(view));
            AddElement(view);
            ClearSelection();
            AddToSelection(view);

            if (connectFrom != null)
            {
                TryAutoConnect(connectFrom, view);
            }

            RefreshEdgeDecorations();
            RefreshAllPortVisibility();
            RefreshAllParamLabels();
            GraphChanged?.Invoke();
        }

        public void OpenPinSpawnSearch(Port draggedPort, Vector2 screenPosition)
        {
            PendingSpawnPosition = GetContentLocalMousePosition();
            SkillGraphSearchProvider.ActiveGraphView = this;
            SkillGraphSearchProvider.ActivePresenter = _presenter;
            SkillGraphSearchProvider.PendingConnectPort = draggedPort?.userData as SkillPortMeta;
            SkillGraphSearchProvider.PendingConnectDirection = draggedPort?.direction ?? Direction.Output;
            SearchWindow.Open(new SearchWindowContext(screenPosition), _searchProvider);
        }

        public void BindSearchProvider(SkillGraphSearchProvider provider)
        {
            _searchProvider = provider;
        }

        public void SetRebuilding(bool value)
        {
            _isRebuilding = value;
        }

        public void RebuildFromModel(SkillGraph graph)
        {
            _isRebuilding = true;
            DeleteElements(graphElements.ToList());

            var nodeViews = new Dictionary<string, SkillNodeView>();
            foreach (var model in graph.Nodes.Values)
            {
                _catalog.TryGetValue(model.ActionType, out var def);
                var view = SkillNodeView.Create(model, def, this);
                view.SetPosition(new Rect(model.X, model.Y, 220, 120));
                view.RegisterCallback<GeometryChangedEvent>(_ => SyncNodePosition(view));
                AddElement(view);
                nodeViews[model.Id] = view;
            }

            foreach (var edge in graph.Edges)
            {
                ConnectModelEdge(edge, nodeViews);
            }

            _isRebuilding = false;
            RefreshEdgeDecorations();
            ScheduleDelayedEdgeDecorations();
            RefreshAllPortVisibility();
            RefreshAllParamLabels();
        }

        public void ConnectModelEdge(SkillEdge model, Dictionary<string, SkillNodeView> nodeViews = null)
        {
            nodeViews ??= nodes.OfType<SkillNodeView>().ToDictionary(n => n.Model.Id, n => n);
            var graphEdge = CreateEdgeElement(model, nodeViews);
            if (graphEdge != null)
            {
                AddElement(graphEdge);
            }
        }

        public void ApplyValidationResult(ValidationResult result)
        {
            var severityMap = SkillValidationParser.BuildNodeSeverityMap(result);
            foreach (var nodeView in nodes.OfType<SkillNodeView>())
            {
                if (severityMap.TryGetValue(nodeView.Model.Id, out var severity))
                {
                    nodeView.SetValidationState(severity);
                }
                else
                {
                    nodeView.SetValidationState(NodeValidationSeverity.None);
                }
            }
        }

        public void FocusNode(string nodeId)
        {
            var nodeView = FindNodeView(nodeId);
            if (nodeView == null)
            {
                return;
            }

            ClearSelection();
            AddToSelection(nodeView);
            FrameSelectedNodes();
        }

        public void FrameSelectedNodes()
        {
            var nodeViews = selection.OfType<SkillNodeView>().ToList();
            if (nodeViews.Count == 0)
            {
                FrameAllNodes();
                return;
            }

            var minX = float.PositiveInfinity;
            var minY = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxY = float.NegativeInfinity;
            foreach (var node in nodeViews)
            {
                var rect = node.GetPosition();
                minX = Mathf.Min(minX, rect.xMin);
                minY = Mathf.Min(minY, rect.yMin);
                maxX = Mathf.Max(maxX, rect.xMax);
                maxY = Mathf.Max(maxY, rect.yMax);
            }

            var bounds = Rect.MinMaxRect(minX, minY, maxX, maxY);
            const float padding = 80f;
            bounds = new Rect(
                bounds.x - padding,
                bounds.y - padding,
                bounds.width + padding * 2,
                bounds.height + padding * 2);

            var viewWidth = layout.width;
            var viewHeight = layout.height;
            if (viewWidth <= 1f || viewHeight <= 1f)
            {
                return;
            }

            var scaleX = viewWidth / Mathf.Max(bounds.width, 1f);
            var scaleY = viewHeight / Mathf.Max(bounds.height, 1f);
            var scale = Mathf.Clamp(Mathf.Min(scaleX, scaleY), 0.35f, 2.6f);
            var offset = new Vector3(
                -bounds.x * scale + (viewWidth - bounds.width * scale) * 0.5f,
                -bounds.y * scale + (viewHeight - bounds.height * scale) * 0.5f,
                0f);
            UpdateViewTransform(offset, new Vector3(scale, scale, scale));
        }

        public void AlignSelectionLeft()
        {
            AlignSelection(alignX: true, alignY: false);
        }

        public void AlignSelectionTop()
        {
            AlignSelection(alignX: false, alignY: true);
        }

        public void AddCommentAtMouse()
        {
            var position = GetContentLocalMousePosition();
            var note = new StickyNote
            {
                title = "Comment",
                contents = string.Empty,
            };
            note.SetPosition(new Rect(position.x, position.y, 220f, 140f));
            AddElement(note);
            GraphChanged?.Invoke();
        }

        private void AlignSelection(bool alignX, bool alignY)
        {
            var nodeViews = selection.OfType<SkillNodeView>().ToList();
            if (nodeViews.Count < 2)
            {
                return;
            }

            if (alignX)
            {
                var minX = nodeViews.Min(n => n.GetPosition().xMin);
                foreach (var node in nodeViews)
                {
                    var rect = node.GetPosition();
                    node.SetPosition(new Rect(minX, rect.y, rect.width, rect.height));
                }
            }

            if (alignY)
            {
                var minY = nodeViews.Min(n => n.GetPosition().yMin);
                foreach (var node in nodeViews)
                {
                    var rect = node.GetPosition();
                    node.SetPosition(new Rect(rect.x, minY, rect.width, rect.height));
                }
            }

            GraphChanged?.Invoke();
        }

        private void TryAutoConnect(SkillPortMeta fromMeta, SkillNodeView newView)
        {
            if (fromMeta == null || newView == null)
            {
                return;
            }

            var fromDirection = SkillGraphSearchProvider.PendingConnectDirection;
            Port output = null;
            Port input = null;

            if (fromMeta.Role == SkillPortRole.Exec)
            {
                if (fromDirection == Direction.Input)
                {
                    output = newView.ExecOutput;
                    input = FindNodeView(fromMeta.NodeId)?.ExecInput;
                }
                else
                {
                    output = FindNodeView(fromMeta.NodeId)?.ExecOutput;
                    input = newView.ExecInput;
                }
            }
            else if (fromMeta.Role == SkillPortRole.DataOut)
            {
                output = FindNodeView(fromMeta.NodeId)?.FindPort(
                    new SkillEdge
                    {
                        EdgeKind = SkillEdgeKind.Data,
                        SourceParam = fromMeta.ParamKey,
                    },
                    isOutput: true);
                input = FindBestDataInput(newView, fromMeta.ParamType);
            }
            else if (fromMeta.Role == SkillPortRole.DataIn)
            {
                input = FindNodeView(fromMeta.NodeId)?.FindPort(
                    new SkillEdge
                    {
                        EdgeKind = SkillEdgeKind.Data,
                        ToParam = fromMeta.ParamKey,
                    },
                    isOutput: false);
                output = FindBestDataOutput(newView, fromMeta.ParamType);
            }

            if (output != null && input != null && output != input)
            {
                var edge = output.ConnectTo(input);
                AddElement(edge);
                AddEdgeToModel(edge);
                if (edge.userData is SkillEdge model)
                {
                    ApplyEdgeStyle(edge, model);
                }
            }
        }

        private static Port FindBestDataInput(SkillNodeView nodeView, string paramType)
        {
            foreach (var port in nodeView.AllPorts())
            {
                if (port.direction != Direction.Input)
                {
                    continue;
                }

                if (port.userData is SkillPortMeta meta
                    && meta.Role == SkillPortRole.DataIn
                    && SkillPortTypes.AreDataTypesCompatible(paramType, meta.ParamType))
                {
                    return port;
                }
            }

            return null;
        }

        private static Port FindBestDataOutput(SkillNodeView nodeView, string paramType)
        {
            if (nodeView.PrimaryOutput != null
                && SkillPortTypes.AreDataTypesCompatible(
                    (nodeView.PrimaryOutput.userData as SkillPortMeta)?.ParamType ?? "number",
                    paramType))
            {
                return nodeView.PrimaryOutput;
            }

            return null;
        }

        private void SyncNodePosition(SkillNodeView view)
        {
            if (_isRebuilding || view?.Model == null)
            {
                return;
            }

            var rect = view.GetPosition();
            if (Mathf.Approximately(rect.x, view.Model.X) && Mathf.Approximately(rect.y, view.Model.Y))
            {
                return;
            }

            view.Model.X = rect.x;
            view.Model.Y = rect.y;
            RefreshEdgeDecorationsForNode(view.Model.Id);
            GraphChanged?.Invoke();
        }

        private Edge CreateEdgeElement(SkillEdge model, Dictionary<string, SkillNodeView> nodeViews)
        {
            if (!nodeViews.TryGetValue(model.FromId, out var fromView)
                || !nodeViews.TryGetValue(model.ToId, out var toView))
            {
                return null;
            }

            var output = fromView.FindPort(model, isOutput: true);
            var input = toView.FindPort(model, isOutput: false);
            if (output == null || input == null)
            {
                return null;
            }

            var edge = output.ConnectTo(input);
            edge.userData = model;
            ApplyEdgeStyle(edge, model);
            return edge;
        }

        private void ApplyEdgeStyle(Edge edge, SkillEdge model)
        {
            if (edge == null || model == null)
            {
                return;
            }

            edge.RemoveFromClassList("skill-exec-edge");
            edge.RemoveFromClassList("skill-data-edge");

            if (model.EdgeKind == SkillEdgeKind.Data)
            {
                edge.AddToClassList("skill-data-edge");
                var inputMeta = edge.input?.userData as SkillPortMeta;
                var color = inputMeta != null
                    ? SkillEditorStyles.ParamTypeColor(inputMeta.ParamType)
                    : SkillEditorStyles.DataEdge;
                color.a = 0.75f;
                edge.edgeControl.inputColor = color;
                edge.edgeControl.outputColor = color;
                var outKey = string.IsNullOrEmpty(model.SourceParam) ? "?" : model.SourceParam;
                edge.tooltip = $"data: {model.FromId}.{outKey} → {model.ToId}.{model.ToParam ?? "?"}";
                return;
            }

            edge.AddToClassList("skill-exec-edge");
            edge.edgeControl.inputColor = SkillEditorStyles.ExecEdge;
            edge.edgeControl.outputColor = SkillEditorStyles.ExecEdge;
        }

        public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter nodeAdapter)
        {
            var startMeta = startPort.userData as SkillPortMeta;
            if (startMeta == null)
            {
                return new List<Port>();
            }

            BeginWireDrag(startPort);

            var result = new List<Port>();
            foreach (var candidate in ports)
            {
                if (candidate == startPort || candidate.node == startPort.node)
                {
                    continue;
                }

                if (candidate.direction == startPort.direction)
                {
                    continue;
                }

                var candidateMeta = candidate.userData as SkillPortMeta;
                if (candidateMeta == null)
                {
                    continue;
                }

                if (IsCompatible(startMeta, candidateMeta))
                {
                    result.Add(candidate);
                }
            }

            return result;
        }

        private static bool IsCompatible(SkillPortMeta from, SkillPortMeta to)
        {
            if (from.Role == SkillPortRole.Exec || to.Role == SkillPortRole.Exec)
            {
                return from.Role == SkillPortRole.Exec && to.Role == SkillPortRole.Exec;
            }

            if (from.Role == SkillPortRole.DataOut)
            {
                if (to.Role != SkillPortRole.DataIn)
                {
                    return false;
                }

                return SkillPortTypes.AreDataTypesCompatible(from.ParamType, to.ParamType);
            }

            return false;
        }

        private GraphViewChange OnGraphViewChanged(GraphViewChange change)
        {
            if (_isRebuilding)
            {
                return change;
            }

            var hasStructuralChange =
                (change.elementsToRemove != null && change.elementsToRemove.Count > 0)
                || (change.edgesToCreate != null && change.edgesToCreate.Count > 0);
            if (hasStructuralChange)
            {
                _presenter.RecordUndoSnapshot();
            }

            if (change.elementsToRemove != null)
            {
                foreach (var element in change.elementsToRemove)
                {
                    if (element is SkillNodeView nodeView)
                    {
                        _presenter.Graph.RemoveNode(nodeView.Model.Id);
                    }
                    else if (element is Edge edge)
                    {
                        RemoveEdgeFromModel(edge);
                    }
                }
            }

            if (change.edgesToCreate != null)
            {
                foreach (var edge in change.edgesToCreate)
                {
                    AddEdgeToModel(edge);
                    if (edge.userData is SkillEdge model)
                    {
                        ApplyEdgeStyle(edge, model);
                    }
                }
            }

            EndWireDrag();
            RefreshEdgeDecorations();
            if (change.edgesToCreate != null && change.edgesToCreate.Count > 0)
            {
                ScheduleDelayedEdgeDecorations();
            }
            RefreshAllPortVisibility();
            RefreshAllParamLabels();
            GraphChanged?.Invoke();
            return change;
        }

        private void AddEdgeToModel(Edge edge)
        {
            var outputMeta = edge.output?.userData as SkillPortMeta;
            var inputMeta = edge.input?.userData as SkillPortMeta;
            if (outputMeta == null || inputMeta == null)
            {
                return;
            }

            if (outputMeta.Role == SkillPortRole.Exec)
            {
                var model = new SkillEdge
                {
                    FromId = outputMeta.NodeId,
                    ToId = inputMeta.NodeId,
                    EdgeKind = SkillEdgeKind.Exec,
                };
                _presenter.Graph.UpsertExecEdge(model.FromId, model.ToId);
                edge.userData = _presenter.Graph.Edges.LastOrDefault(e =>
                    e.EdgeKind == SkillEdgeKind.Exec && e.FromId == model.FromId && e.ToId == model.ToId);
                return;
            }

            string sourceParam = null;
            if (outputMeta.Role == SkillPortRole.DataOut)
            {
                sourceParam = outputMeta.ParamKey;
            }

            edge.userData = _presenter.Graph.UpsertDataLink(
                outputMeta.NodeId,
                inputMeta.NodeId,
                inputMeta.ParamKey,
                sourceParam);
        }

        public void SyncDataEdgeUserData(string fromId, string toId, string toParam, SkillEdge model)
        {
            if (model == null)
            {
                return;
            }

            foreach (var element in edges.ToList())
            {
                if (element is not Edge graphEdge)
                {
                    continue;
                }

                if (graphEdge.output?.userData is not SkillPortMeta outputMeta
                    || graphEdge.input?.userData is not SkillPortMeta inputMeta)
                {
                    continue;
                }

                if (outputMeta.NodeId == fromId
                    && inputMeta.NodeId == toId
                    && string.Equals(inputMeta.ParamKey ?? string.Empty, toParam ?? string.Empty, StringComparison.Ordinal))
                {
                    graphEdge.userData = model;
                    ApplyEdgeStyle(graphEdge, model);
                    RefreshEdgeDecorations();
                    return;
                }
            }
        }

        private void RemoveEdgeFromModel(Edge edge)
        {
            if (edge.userData is SkillEdge model)
            {
                if (model.EdgeKind == SkillEdgeKind.Exec)
                {
                    _presenter.Graph.RemoveExecEdge(model.FromId, model.ToId);
                }
                else
                {
                    _presenter.Graph.RemoveDataLink(model.FromId, model.ToId, model.ToParam);
                }

                return;
            }

            var outputMeta = edge.output?.userData as SkillPortMeta;
            var inputMeta = edge.input?.userData as SkillPortMeta;
            if (outputMeta == null || inputMeta == null)
            {
                return;
            }

            if (outputMeta.Role == SkillPortRole.Exec)
            {
                _presenter.Graph.RemoveExecEdge(outputMeta.NodeId, inputMeta.NodeId);
            }
            else
            {
                _presenter.Graph.RemoveDataLink(
                    outputMeta.NodeId,
                    inputMeta.NodeId,
                    inputMeta.ParamKey);
            }
        }

        private void RefreshEdgeDecorations()
        {
            var edgeList = edges.ToList();
            SkillExecOrderHelper.Refresh(_presenter.Graph, edgeList);
            SkillDataEdgeLabelHelper.Refresh(_presenter.Graph, edgeList, _catalog);
        }

        private void RefreshEdgeDecorationsForNode(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId))
            {
                return;
            }

            var edgeList = edges.ToList();
            SkillExecOrderHelper.RefreshPositionsForNode(edgeList, nodeId);
            SkillDataEdgeLabelHelper.RefreshPositionsForNode(edgeList, nodeId);
        }

        private void ScheduleDelayedEdgeDecorations()
        {
            schedule.Execute(RefreshEdgeDecorations).ExecuteLater(1);
            schedule.Execute(RefreshEdgeDecorations).ExecuteLater(32);
        }

        private void OnWireDragMouseMove(MouseMoveEvent evt)
        {
            if (!_wireDrag.IsActive || panel == null)
            {
                return;
            }

            var picked = panel.Pick(evt.mousePosition);
            var port = picked as Port;
            if (port == null && picked != null)
            {
                port = picked.GetFirstAncestorOfType<Port>();
            }

            UpdateWireDragHover(port);
        }

        private void OnDragUpdated(DragUpdatedEvent evt)
        {
            if (DragAndDrop.GetGenericData(DragActionTypeKey) == null)
            {
                return;
            }

            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            evt.StopPropagation();
        }

        private void OnDragPerform(DragPerformEvent evt)
        {
            if (DragAndDrop.GetGenericData(DragActionTypeKey) is not int actionType)
            {
                return;
            }

            _panelMousePosition = evt.mousePosition;
            _hasPanelMousePosition = true;
            CreateNodeAt(actionType, GetContentLocalMousePosition());
            DragAndDrop.AcceptDrag();
            evt.StopPropagation();
        }

        private void OnKeyDown(KeyDownEvent evt)
        {
            if (!ShouldHandleGraphShortcut(evt))
            {
                return;
            }

            if (evt.actionKey && evt.keyCode == KeyCode.Z && !evt.shiftKey)
            {
                if (_presenter.TryUndo())
                {
                    evt.StopPropagation();
                }

                return;
            }

            if (evt.actionKey && (evt.keyCode == KeyCode.Y || (evt.keyCode == KeyCode.Z && evt.shiftKey)))
            {
                if (_presenter.TryRedo())
                {
                    evt.StopPropagation();
                }

                return;
            }

            if (evt.keyCode == KeyCode.F)
            {
                FrameSelectedNodes();
                evt.StopPropagation();
                return;
            }

            if (evt.actionKey && evt.keyCode == KeyCode.C)
            {
                _lastCopyPayload = SkillGraphCopyPaste.SerializeSelection(this, selection.OfType<GraphElement>());
                evt.StopPropagation();
                return;
            }

            if (evt.actionKey && evt.keyCode == KeyCode.V && !string.IsNullOrEmpty(_lastCopyPayload))
            {
                SkillGraphCopyPaste.Paste(this, _lastCopyPayload, GetContentLocalMousePosition());
                evt.StopPropagation();
            }
        }

        private void OnCaptureMouseDown(MouseDownEvent evt)
        {
            if (_isRebuilding || evt.target is not VisualElement target)
            {
                return;
            }

            if (target.GetFirstAncestorOfType<SkillNodeView>() == null)
            {
                return;
            }

            _dragStartSnapshot = SkillGraphCloner.Clone(_presenter.Graph);
        }

        private void OnCaptureMouseUp(MouseUpEvent evt)
        {
            if (_dragStartSnapshot == null || _isRebuilding)
            {
                return;
            }

            if (HasNodeLayoutChanged(_dragStartSnapshot, _presenter.Graph))
            {
                _presenter.UndoHistory.Push(_dragStartSnapshot);
            }

            _dragStartSnapshot = null;
        }

        private static bool ShouldHandleGraphShortcut(EventBase evt)
        {
            for (var element = evt.target as VisualElement; element != null; element = element.parent)
            {
                if (IsTextInputElement(element))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsTextInputElement(VisualElement element)
        {
            for (var type = element.GetType(); type != null; type = type.BaseType)
            {
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(TextInputBaseField<>))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasNodeLayoutChanged(SkillGraph before, SkillGraph after)
        {
            if (before?.Nodes == null || after?.Nodes == null)
            {
                return false;
            }

            if (before.Nodes.Count != after.Nodes.Count)
            {
                return true;
            }

            foreach (var pair in after.Nodes)
            {
                if (!before.Nodes.TryGetValue(pair.Key, out var previous))
                {
                    return true;
                }

                if (!Mathf.Approximately(previous.X, pair.Value.X)
                    || !Mathf.Approximately(previous.Y, pair.Value.Y))
                {
                    return true;
                }
            }

            return false;
        }

        private string SerializeSelection(IEnumerable<GraphElement> elements)
        {
            _lastCopyPayload = SkillGraphCopyPaste.SerializeSelection(this, elements);
            return _lastCopyPayload;
        }

        private void UnserializeAndPaste(string operationName, string data)
        {
            SkillGraphCopyPaste.Paste(this, data, GetContentLocalMousePosition());
        }

        private bool CanPasteSerializedData(string data)
        {
            return !string.IsNullOrEmpty(data);
        }

        private void OpenCreateNodeSearch(Vector2 screenPosition)
        {
            PendingSpawnPosition = GetContentLocalMousePosition();
            SkillGraphSearchProvider.ActiveGraphView = this;
            SkillGraphSearchProvider.ActivePresenter = _presenter;
            SkillGraphSearchProvider.PendingConnectPort = null;
            SkillGraphSearchProvider.PendingConnectDirection = Direction.Output;
            SearchWindow.Open(new SearchWindowContext(screenPosition), _searchProvider);
        }

        private void OnNodeCreationRequest(NodeCreationContext context)
        {
            if (_searchProvider == null)
            {
                return;
            }

            OpenCreateNodeSearch(context.screenMousePosition);
        }

        public override void BuildContextualMenu(ContextualMenuPopulateEvent evt)
        {
            base.BuildContextualMenu(evt);

            if (evt.target is Edge edge && edge.input != null && edge.output != null)
            {
                evt.menu.AppendAction(
                    "Break Link",
                    _ => DeleteElements(new List<GraphElement> { edge }));
            }

            if (_searchProvider != null)
            {
                evt.menu.AppendAction(
                    "Create Node",
                    _ =>
                    {
                        _panelMousePosition = evt.mousePosition;
                        _hasPanelMousePosition = true;
                        OpenCreateNodeSearch(SkillGraphCoordinates.PanelToScreen(panel, evt.mousePosition));
                    });
            }

            evt.menu.AppendAction(
                "Add Comment",
                _ =>
                {
                    _panelMousePosition = evt.mousePosition;
                    _hasPanelMousePosition = true;
                    AddCommentAtMouse();
                });

            if (selection.OfType<SkillNodeView>().Count() >= 2)
            {
                evt.menu.AppendAction("Align/Left", _ => AlignSelectionLeft());
                evt.menu.AppendAction("Align/Top", _ => AlignSelectionTop());
            }
        }

        public SkillNodeView FindNodeView(string nodeId)
        {
            return nodes.OfType<SkillNodeView>().FirstOrDefault(n => n.Model.Id == nodeId);
        }

        public void FrameAllNodes()
        {
            FrameAll();
        }

        public override void AddToSelection(ISelectable selectable)
        {
            base.AddToSelection(selectable);
            RefreshAllPortVisibility();
            RaiseSelectionContextChanged();
        }

        public override void RemoveFromSelection(ISelectable selectable)
        {
            base.RemoveFromSelection(selectable);
            RefreshAllPortVisibility();
            RaiseSelectionContextChanged();
        }

        public override void ClearSelection()
        {
            base.ClearSelection();
            RefreshAllPortVisibility();
            RaiseSelectionContextChanged();
        }

        private void RaiseSelectionContextChanged()
        {
            SkillNodeView selectedNode = null;
            Edge selectedDataEdge = null;
            foreach (var item in selection)
            {
                if (item is SkillNodeView nodeView)
                {
                    selectedNode = nodeView;
                    break;
                }
            }

            foreach (var item in selection)
            {
                if (item is Edge edge
                    && edge.userData is SkillEdge skillEdge
                    && skillEdge.EdgeKind == SkillEdgeKind.Data)
                {
                    selectedDataEdge = edge;
                    break;
                }
            }

            SelectionContextChanged?.Invoke(selectedNode, selectedDataEdge);
        }
    }
}
