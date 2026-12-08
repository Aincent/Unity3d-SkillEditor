using System;
using System.Collections.Generic;
using System.Linq;
using SkillEditor.Data;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    public sealed class SkillNodeView : Node
    {
        private sealed class ParamRowUi
        {
            public VisualElement Row;
            public VisualElement Middle;
            public Label NameLabel;
            public VisualElement EditorHost;
            public Label LinkedLabel;
            public Port InPort;
            public VisualElement RightSlot;
            public bool LastWasLinked;
        }

        public SkillNode Model { get; private set; }
        public Port ExecInput { get; private set; }
        public Port ExecOutput { get; private set; }
        public Port PrimaryOutput { get; private set; }

        private SkillGraphView _graphView;
        private ActionDefinition _definition;
        private readonly List<string> _paramOrder = new List<string>();
        private readonly Dictionary<string, Port> _paramInPorts = new Dictionary<string, Port>();
        private readonly Dictionary<string, ParamRowUi> _paramRows = new Dictionary<string, ParamRowUi>();
        private string _primaryOutputKey;
        private readonly Dictionary<string, Port> _execOutputs = new Dictionary<string, Port>();
        private string _execDefaultOutput;

        private const float NodeMinWidth = 260f;
        private const float NodeMaxWidth = 300f;
        private const float InlineEditorMaxWidth = 96f;
        private const float PortColumnWidth = 28f;
        private const float RowHeight = 24f;

        public static SkillNodeView Create(SkillNode model, ActionDefinition def, SkillGraphView graphView)
        {
            var view = new SkillNodeView();
            view._graphView = graphView;
            view.Build(model, def);
            return view;
        }

        public void BindGraphView(SkillGraphView graphView)
        {
            _graphView = graphView;
            RefreshPortVisibility();
        }

        public void SetValidationState(NodeValidationSeverity severity)
        {
            RemoveFromClassList("skill-node-error");
            RemoveFromClassList("skill-node-warning");
            switch (severity)
            {
                case NodeValidationSeverity.Error:
                    AddToClassList("skill-node-error");
                    break;
                case NodeValidationSeverity.Warning:
                    AddToClassList("skill-node-warning");
                    break;
            }
        }

        public void RefreshParamLabels()
        {
            if (Model == null || _definition?.Params == null)
            {
                return;
            }

            foreach (var key in _paramOrder)
            {
                if (!_definition.Params.TryGetValue(key, out var spec))
                {
                    continue;
                }

                var rowVisible = SkillNodeParamFormatter.IsParamVisible(Model, spec)
                                 && (!spec.Advanced || IsAdvancedRowShown(key, spec));
                SetRowVisible(key, rowVisible);
                if (!rowVisible)
                {
                    continue;
                }

                Model.Params.TryGetValue(key, out var value);
                if (value == null && spec.Default != null)
                {
                    value = spec.Default;
                }

                RefreshParamRow(key, spec, value);
            }
        }

        private void Build(SkillNode model, ActionDefinition def)
        {
            Model = model;
            _definition = def;
            viewDataKey = model.Id;
            title = def != null ? def.DisplayName : model.ActionType.ToString();
            tooltip = model.Id + "  type=" + model.ActionType;

            var titleColor = SkillEditorStyles.CategoryColor(def);
            titleContainer.style.backgroundColor = new StyleColor(titleColor);
            mainContainer.style.backgroundColor = new StyleColor(new Color(0.17f, 0.19f, 0.23f));
            ApplyNodeWidthClamp();
            SetupBodyContainer();

            capabilities &= ~Capabilities.Collapsible;
            if (titleButtonContainer != null)
            {
                titleButtonContainer.style.display = DisplayStyle.None;
            }

            BuildTitleBarPorts(def);
            BuildParamRows(def);
            RefreshParamLabels();
            RefreshExpandedState();
            RefreshPorts();
            RefreshPortVisibility();
        }

        /// <summary>
        /// 每行一个横向容器：[左引脚] [中间内容] [右引脚]，保证三列同行对齐。
        /// </summary>
        private void SetupBodyContainer()
        {
            inputContainer.style.display = DisplayStyle.None;
            outputContainer.style.display = DisplayStyle.None;

            extensionContainer.AddToClassList("skill-node-body");
            extensionContainer.style.display = DisplayStyle.Flex;
            extensionContainer.style.flexDirection = FlexDirection.Column;
            extensionContainer.style.flexGrow = 1;
            extensionContainer.style.flexShrink = 1;
            extensionContainer.style.minWidth = 120;
            extensionContainer.style.overflow = Overflow.Hidden;
            extensionContainer.style.position = Position.Relative;
        }

        private void ApplyNodeWidthClamp()
        {
            AddToClassList("skill-node-clamped");
            style.minWidth = NodeMinWidth;
            style.maxWidth = NodeMaxWidth;
            style.overflow = Overflow.Hidden;
            mainContainer.style.overflow = Overflow.Hidden;
        }

        private static VisualElement CreateNodeRow()
        {
            var row = new VisualElement();
            row.AddToClassList("skill-node-row");
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.minHeight = RowHeight;
            row.style.height = RowHeight;
            row.style.maxHeight = RowHeight;
            row.style.width = Length.Percent(100);
            row.style.overflow = Overflow.Visible;
            return row;
        }

        private static VisualElement CreateLeftSlot(Port port)
        {
            var slot = new VisualElement();
            slot.AddToClassList("skill-node-left-slot");
            slot.style.width = PortColumnWidth;
            slot.style.minWidth = PortColumnWidth;
            slot.style.maxWidth = PortColumnWidth;
            slot.style.flexShrink = 0;
            slot.style.alignItems = Align.Center;
            slot.style.justifyContent = Justify.FlexStart;
            slot.style.overflow = Overflow.Visible;
            if (port != null)
            {
                slot.Add(port);
            }

            return slot;
        }

        private static VisualElement CreateRowMiddle()
        {
            var middle = new VisualElement();
            middle.AddToClassList("skill-node-row-middle");
            middle.style.flexDirection = FlexDirection.Row;
            middle.style.alignItems = Align.Center;
            middle.style.flexGrow = 1;
            middle.style.flexShrink = 1;
            middle.style.minWidth = 0;
            middle.style.overflow = Overflow.Hidden;
            middle.RegisterCallback<MouseDownEvent>(evt => evt.StopPropagation());
            middle.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation());
            return middle;
        }

        private static VisualElement CreateRightSlot(Port port)
        {
            var slot = new VisualElement();
            slot.AddToClassList("skill-node-right-slot");
            slot.style.width = PortColumnWidth;
            slot.style.minWidth = PortColumnWidth;
            slot.style.maxWidth = PortColumnWidth;
            slot.style.flexShrink = 0;
            slot.style.alignItems = Align.Center;
            slot.style.justifyContent = Justify.FlexEnd;
            slot.style.overflow = Overflow.Visible;
            if (port != null)
            {
                slot.Add(port);
            }

            return slot;
        }

        private void BuildTitleBarPorts(ActionDefinition def)
        {
            titleContainer.AddToClassList("skill-node-title-bar");
            titleContainer.style.flexDirection = FlexDirection.Row;
            titleContainer.style.alignItems = Align.Center;
            titleContainer.style.paddingLeft = 2;
            titleContainer.style.paddingRight = 2;

            // 触发器根节点没有 exec 入口。
            if (def == null || def.ExecInput)
            {
                ExecInput = CreatePort(Direction.Input, SkillPortRole.Exec, null, string.Empty, null);
                titleContainer.Insert(0, CreateLeftSlot(ExecInput));
                BindEdgeConnector(ExecInput);
                SyncPortCap(ExecInput);
            }
            else
            {
                titleContainer.Insert(0, CreateLeftSlot(null));
            }

            var titleLabel = titleContainer.Q<Label>();
            if (titleLabel != null)
            {
                titleLabel.style.flexGrow = 1;
                titleLabel.style.flexShrink = 1;
                titleLabel.style.minWidth = 0;
                titleLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            }

            var rightGroup = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    flexShrink = 0,
                },
            };

            if (def != null && ActionOutputRegistry.GetOutputs(def).Count > 0)
            {
                _primaryOutputKey = ActionOutputRegistry.GetDefaultOutputKey(def);
                var portType = ActionOutputRegistry.ResolveOutputPortType(def, _primaryOutputKey);
                PrimaryOutput = CreatePort(Direction.Output, SkillPortRole.DataOut, _primaryOutputKey, string.Empty, portType);
                ((SkillPortMeta)PrimaryOutput.userData).Outputs = ActionOutputRegistry.GetOutputs(def);
                PrimaryOutput.tooltip = $"Return ({_primaryOutputKey}: {PortTypes.Normalize(portType)})\n其他输出："
                                        + string.Join(", ", ActionOutputRegistry.GetOutputs(def)
                                            .Where(o => o.Key != _primaryOutputKey)
                                            .Select(o => o.Key + ":" + PortTypes.Normalize(o.Type)));
                rightGroup.Add(CreateRightSlot(PrimaryOutput));
                BindEdgeConnector(PrimaryOutput);
                SyncPortCap(PrimaryOutput);
            }

            // exec 出口：普通节点一个；8000 条件分支有 true / false，8002 循环有 body / done，各带一个小标签。
            _execDefaultOutput = def?.ExecDefaultOutput;
            var named = def != null && def.HasNamedExecOutputs;
            var execNames = named ? def.ExecOutputs : new List<string> { null };
            foreach (var execName in execNames)
            {
                var execPort = CreatePort(Direction.Output, SkillPortRole.Exec, null, string.Empty, null);
                ((SkillPortMeta)execPort.userData).ExecPort = execName;
                if (named)
                {
                    execPort.tooltip = execName switch
                    {
                        "body" => "body：对每一项执行一次（循环体只能从 done 离开）",
                        "done" => "done：循环结束后执行一次",
                        "true" => "true：条件成立时走",
                        "false" => "false：条件不成立时走（节点报错或缺值时两个出口都不走）",
                        _ => execName,
                    };
                    var tag = new Label(execName);
                    tag.AddToClassList("skill-node-exec-port-label");
                    tag.style.fontSize = 9;
                    tag.style.marginLeft = 2;
                    tag.style.marginRight = -4;
                    tag.style.color = new StyleColor(new Color(0.85f, 0.9f, 0.95f));
                    tag.pickingMode = PickingMode.Ignore;
                    rightGroup.Add(tag);
                }

                rightGroup.Add(CreateRightSlot(execPort));
                BindEdgeConnector(execPort);
                SyncPortCap(execPort);
                _execOutputs[execName ?? string.Empty] = execPort;
                ExecOutput ??= execPort;
            }

            titleContainer.Add(rightGroup);
        }

        private void BuildParamRows(ActionDefinition def)
        {
            if (def?.Params == null)
            {
                return;
            }

            var keys = def.Params.Keys.ToList();
            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                var spec = def.Params[key];
                // 引脚类型用服务端端口类型（number / bool / string / entity / entity_list / any）。
                var typeName = spec?.PinType ?? PortTypes.Any;
                _paramOrder.Add(key);

                var row = CreateNodeRow();
                row.AddToClassList("skill-node-param-row");
                if (!string.IsNullOrEmpty(spec?.Tip))
                {
                    row.tooltip = spec.Tip;
                }

                // 只能填静态值的参数（变量名、join、服务端没声明成端口的参数）不出输入引脚。
                Port inPort = null;
                if (spec == null || !spec.Static)
                {
                    inPort = CreatePort(Direction.Input, SkillPortRole.DataIn, key, string.Empty, typeName);
                    inPort.tooltip = key + ": " + PortTypes.Normalize(typeName)
                                     + (spec != null && spec.Required ? "（必填）" : string.Empty)
                                     + (spec != null && spec.Optional ? "（可缺值）" : string.Empty);
                    _paramInPorts[key] = inPort;
                    BindEdgeConnector(inPort);
                }

                row.Add(CreateLeftSlot(inPort));

                var middle = CreateRowMiddle();
                var rowUi = BuildParamRowUi(key, spec, middle);
                row.Add(middle);
                row.Add(CreateRightSlot(null));

                rowUi.Row = row;
                rowUi.Middle = middle;
                rowUi.InPort = inPort;

                extensionContainer.Add(row);
                _paramRows[key] = rowUi;
                SyncPortCap(inPort);
            }
        }

        public bool IsValidOutputKey(string outputKey)
        {
            return _definition != null && ActionOutputRegistry.IsValidOutputKey(_definition, outputKey);
        }

        private ParamRowUi BuildParamRowUi(string key, ActionParamSpec spec, VisualElement middle)
        {
            var displayName = ActionCatalogLoader.GetParamDisplayName(_definition, key);
            var nameLabel = new Label(displayName + (spec != null && spec.Required ? "*: " : ": "));
            nameLabel.AddToClassList("skill-node-param-label");
            nameLabel.style.flexShrink = 0;
            middle.Add(nameLabel);

            var linkedLabel = new Label("(linked)");
            linkedLabel.AddToClassList("skill-node-linked-label");
            linkedLabel.style.display = DisplayStyle.None;
            linkedLabel.style.flexGrow = 1;
            linkedLabel.style.flexShrink = 1;
            linkedLabel.style.minWidth = 0;
            linkedLabel.style.overflow = Overflow.Hidden;
            linkedLabel.style.textOverflow = TextOverflow.Ellipsis;
            linkedLabel.style.whiteSpace = WhiteSpace.NoWrap;
            middle.Add(linkedLabel);

            var editorHost = new VisualElement
            {
                style =
                {
                    flexGrow = 1,
                    flexShrink = 1,
                    minWidth = 0,
                    maxWidth = InlineEditorMaxWidth,
                },
            };
            editorHost.AddToClassList("skill-node-inline-field");
            editorHost.focusable = false;
            middle.Add(editorHost);

            var rowUi = new ParamRowUi
            {
                NameLabel = nameLabel,
                EditorHost = editorHost,
                LinkedLabel = linkedLabel,
            };

            BuildInlineEditor(editorHost, key, spec);
            return rowUi;
        }

        private void RefreshParamRow(string key, ActionParamSpec spec, object value)
        {
            if (!_paramRows.TryGetValue(key, out var rowUi))
            {
                return;
            }

            var linked = IsParamLinked(key);
            var linkedChanged = rowUi.LastWasLinked != linked;
            rowUi.LastWasLinked = linked;

            rowUi.NameLabel.style.display = linked ? DisplayStyle.None : DisplayStyle.Flex;
            rowUi.LinkedLabel.style.display = linked ? DisplayStyle.Flex : DisplayStyle.None;
            rowUi.EditorHost.style.display = linked ? DisplayStyle.None : DisplayStyle.Flex;

            if (linked)
            {
                rowUi.LinkedLabel.text = SkillNodeParamFormatter.FormatParamLine(_definition, key, value);
                return;
            }

            if (rowUi.EditorHost.childCount == 0 || linkedChanged)
            {
                rowUi.EditorHost.Clear();
                BuildInlineEditor(rowUi.EditorHost, key, spec);
            }
        }

        private void BuildInlineEditor(VisualElement host, string key, ActionParamSpec spec)
        {
            var schema = _graphView?.Presenter?.Schema ?? new ActionCatalogSchema();
            var resolved = ParamSpecResolver.Resolve(spec, schema);
            if (spec != null && spec.IsConnectOnly)
            {
                // 实体 / 实体列表没有可填的静态值，只能连线。
                var hint = new Label("(连线)");
                hint.AddToClassList("skill-node-linked-label");
                hint.style.opacity = 0.6f;
                host.Add(hint);
                return;
            }

            EnsureParamDefault(key, resolved);

            switch (resolved.Type)
            {
                case "any":
                case "json":
                    BuildAnyInlineEditor(host, key);
                    break;
                case "bool":
                    var toggle = new Toggle { value = Convert.ToBoolean(GetParamValue(key)), focusable = true };
                    CompactInlineControl(toggle);
                    toggle.RegisterValueChangedCallback(evt =>
                    {
                        RecordInlineUndo();
                        ApplyInlineParam(key, evt.newValue);
                    });
                    host.Add(toggle);
                    break;
                case "int":
                    var intField = new IntegerField { value = Convert.ToInt32(GetParamValue(key) ?? 0), focusable = true };
                    CompactInlineControl(intField);
                    RegisterInlineUndoOnFocus(intField);
                    intField.RegisterValueChangedCallback(evt => ApplyInlineParam(key, evt.newValue));
                    host.Add(intField);
                    break;
                case "number":
                    var numField = new TextField { value = Convert.ToString(GetParamValue(key) ?? "0"), focusable = true };
                    CompactInlineControl(numField);
                    RegisterInlineUndoOnFocus(numField);
                    numField.RegisterValueChangedCallback(evt =>
                    {
                        if (double.TryParse(
                                evt.newValue,
                                System.Globalization.NumberStyles.Any,
                                System.Globalization.CultureInfo.InvariantCulture,
                                out var d))
                        {
                            ApplyInlineParam(key, d);
                        }
                    });
                    host.Add(numField);
                    break;
                case "enum":
                    BuildEnumInlineEditor(host, key, spec);
                    break;
                case "list_int":
                case "list_number":
                case "list_string":
                    BuildListInlineEditor(host, key, resolved);
                    break;
                default:
                    var textField = new TextField { value = Convert.ToString(GetParamValue(key) ?? string.Empty), focusable = true };
                    CompactInlineControl(textField);
                    RegisterInlineUndoOnFocus(textField);
                    textField.RegisterValueChangedCallback(evt => ApplyInlineParam(key, evt.newValue));
                    host.Add(textField);
                    break;
            }
        }

        /// <summary>
        /// any / json：填什么存什么类型。能按 JSON 解析的（数字、true / false、{...}、[...]）按解析结果存，
        /// 其余按字符串存；清空 = 不配这个参数。
        /// </summary>
        private void BuildAnyInlineEditor(VisualElement host, string key)
        {
            var current = GetParamValue(key);
            var field = new TextField
            {
                value = current == null
                    ? string.Empty
                    : current is string text ? text : Newtonsoft.Json.JsonConvert.SerializeObject(current),
                focusable = true,
            };
            CompactInlineControl(field);
            RegisterInlineUndoOnFocus(field);
            field.RegisterValueChangedCallback(evt => ApplyInlineParam(key, ParseAnyValue(evt.newValue)));
            host.Add(field);
        }

        internal static object ParseAnyValue(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            var trimmed = text.Trim();
            var first = trimmed[0];
            // 以 0 开头的多位数字（如 0101）按字符串存，不当数字解析。
            var leadingZero = trimmed.Length > 1 && first == '0' && char.IsDigit(trimmed[1]);
            var looksJson = !leadingZero
                            && (first == '{' || first == '[' || first == '-' || char.IsDigit(first)
                                || trimmed == "true" || trimmed == "false");
            if (looksJson)
            {
                try
                {
                    var token = Newtonsoft.Json.Linq.JToken.Parse(trimmed);
                    switch (token.Type)
                    {
                        case Newtonsoft.Json.Linq.JTokenType.Integer:
                            return token.ToObject<long>();
                        case Newtonsoft.Json.Linq.JTokenType.Float:
                            return token.ToObject<double>();
                        case Newtonsoft.Json.Linq.JTokenType.Boolean:
                            return token.ToObject<bool>();
                        case Newtonsoft.Json.Linq.JTokenType.Object:
                        case Newtonsoft.Json.Linq.JTokenType.Array:
                            return token;
                    }
                }
                catch (Exception)
                {
                    // 还没输完或本来就是普通文本：按字符串存。
                }
            }

            return trimmed;
        }

        /// <summary>不常用的参数行：选中节点、已连线、或已经填了值时才显示。</summary>
        private bool IsAdvancedRowShown(string key, ActionParamSpec spec)
        {
            if (_graphView != null && _graphView.IsNodeSelected(this))
            {
                return true;
            }

            if (IsParamLinked(key))
            {
                return true;
            }

            var value = GetParamValue(key);
            if (value == null || (value is string text && text.Length == 0))
            {
                return false;
            }

            return spec.Default == null
                   || !string.Equals(
                       ActionCatalogLoader.CoerceEnumKeyString(value),
                       ActionCatalogLoader.CoerceEnumKeyString(spec.Default),
                       StringComparison.Ordinal);
        }

        private void EnsureParamDefault(string key, ResolvedParamSpec resolved)
        {
            if (Model.Params.ContainsKey(key))
            {
                return;
            }

            // 不常用的参数不主动写默认值：不配就是服务端默认行为。
            if (resolved.Source != null && resolved.Source.Advanced)
            {
                return;
            }

            if (resolved.Default != null || ParamTypeRegistry.IsListType(resolved.Type))
            {
                Model.Params[key] = resolved.Default ?? ListParamHelper.CreateEmptyList(resolved.Type);
            }
        }

        private void BuildListInlineEditor(VisualElement host, string key, ResolvedParamSpec resolved)
        {
            var joinSep = resolved.Separators.Count > 0 ? resolved.Separators[0] : "|";
            var listField = new TextField
            {
                value = ListParamHelper.Format(GetParamValue(key) ?? resolved.Default, resolved.Type, joinSep),
                focusable = true,
            };
            if (!string.IsNullOrEmpty(resolved.Placeholder))
            {
                SkillTextFieldHelper.ApplyPlaceholder(listField, resolved.Placeholder);
            }

            CompactInlineControl(listField);
            RegisterInlineUndoOnFocus(listField);
            listField.RegisterValueChangedCallback(evt =>
            {
                var parsed = ListParamHelper.Parse(
                    evt.newValue,
                    resolved.Type,
                    resolved.Separators,
                    out _);
                ApplyInlineParam(key, parsed);
            });
            host.Add(listField);
        }

        private void BuildEnumInlineEditor(VisualElement host, string key, ActionParamSpec spec)
        {
            if (spec.OptionsMap == null || spec.OptionsMap.Count == 0)
            {
                if (spec.Options != null && spec.Options.Count > 0)
                {
                    var current = Convert.ToString(GetParamValue(key) ?? spec.Default ?? spec.Options[0]);
                    var optionIndex = spec.Options.IndexOf(current);
                    if (optionIndex < 0)
                    {
                        optionIndex = 0;
                    }

                    var optionsPopup = new PopupField<string>(spec.Options, optionIndex) { focusable = true };
                    CompactEnumPopup(optionsPopup);
                    optionsPopup.RegisterValueChangedCallback(evt =>
                    {
                        RecordInlineUndo();
                        ApplyInlineParam(key, evt.newValue);
                    });
                    host.Add(optionsPopup);
                    return;
                }

                var textField = new TextField { value = Convert.ToString(GetParamValue(key) ?? string.Empty), focusable = true };
                CompactInlineControl(textField);
                RegisterInlineUndoOnFocus(textField);
                textField.RegisterValueChangedCallback(evt => ApplyInlineParam(key, evt.newValue));
                host.Add(textField);
                return;
            }

            var labels = spec.OptionsMap.Values.ToList();
            var index = ActionCatalogLoader.ResolveEnumIndex(spec, GetParamValue(key));

            var popup = new PopupField<string>(labels, index) { focusable = true };
            CompactEnumPopup(popup);
            popup.RegisterValueChangedCallback(evt =>
            {
                var stored = ActionCatalogLoader.ResolveEnumStoredValue(spec, evt.newValue);
                if (stored != null)
                {
                    RecordInlineUndo();
                    ApplyInlineParam(key, stored);
                }
            });
            host.Add(popup);
        }

        private void RecordInlineUndo()
        {
            _graphView?.Presenter?.RecordUndoSnapshot();
        }

        private void RegisterInlineUndoOnFocus(VisualElement field)
        {
            field.RegisterCallback<FocusInEvent>(_ => RecordInlineUndo());
        }

        private static void CompactEnumPopup(PopupField<string> popup)
        {
            popup.style.height = 18;
            popup.style.minHeight = 18;
            popup.style.maxHeight = 18;
            popup.style.marginTop = 0;
            popup.style.marginBottom = 0;
            popup.style.flexShrink = 1;
            popup.style.flexGrow = 1;
            popup.style.minWidth = 72;
            popup.style.maxWidth = 120;
            popup.focusable = true;
            popup.pickingMode = PickingMode.Position;
        }

        private static void CompactInlineControl(VisualElement control)
        {
            control.style.height = 18;
            control.style.minHeight = 18;
            control.style.maxHeight = 18;
            control.style.marginTop = 0;
            control.style.marginBottom = 0;
            control.style.flexShrink = 1;
            control.style.flexGrow = 1;
            control.style.minWidth = 0;
            control.style.maxWidth = InlineEditorMaxWidth;
            control.focusable = true;
            control.pickingMode = PickingMode.Position;
        }

        private void ApplyInlineParam(string key, object value)
        {
            if (value == null)
            {
                Model.Params.Remove(key);
            }
            else
            {
                Model.Params[key] = value;
            }

            if (_definition?.Params != null
                && _definition.Params.Values.Any(s =>
                    s?.VisibleIf != null && s.VisibleIf.Param == key))
            {
                RefreshParamLabels();
            }

            _graphView?.NotifyGraphChangedPublic();
        }

        private object GetParamValue(string key)
        {
            return Model.Params.ContainsKey(key) ? Model.Params[key] : null;
        }

        private bool IsParamLinked(string paramKey)
        {
            var graph = _graphView?.PresenterGraph;
            if (graph == null)
            {
                return false;
            }

            return graph.Edges.Any(e =>
                e.EdgeKind == SkillEdgeKind.Data
                && e.ToId == Model.Id
                && string.Equals(e.ToParam, paramKey, StringComparison.Ordinal));
        }

        private void BindEdgeConnector(Port port)
        {
            if (port == null || _graphView?.EdgeConnectorListener == null)
            {
                return;
            }

            if (port.ClassListContains("skill-edge-bound"))
            {
                return;
            }

            port.AddToClassList("skill-edge-bound");
            port.AddManipulator(new EdgeConnector<Edge>(_graphView.EdgeConnectorListener));
        }

        private Port CreatePort(Direction direction, SkillPortRole role, string paramKey, string portName, string paramType)
        {
            var capacity = role switch
            {
                SkillPortRole.Exec => Port.Capacity.Multi,
                SkillPortRole.DataOut => Port.Capacity.Multi,
                _ => Port.Capacity.Single,
            };
            var type = SkillPortTypes.ToPortSystemType(paramType);
            var port = InstantiatePort(Orientation.Horizontal, direction, capacity, type);
            port.portName = portName ?? string.Empty;
            port.userData = new SkillPortMeta
            {
                NodeId = Model.Id,
                Role = role,
                ParamKey = paramKey,
                ParamType = paramType,
            };

            var color = role == SkillPortRole.Exec
                ? Color.white
                : SkillEditorStyles.ParamTypeColor(paramType);
            port.portColor = color;
            ConfigureConnectorOnlyPort(port, direction);
            return port;
        }

        private static void ConfigureConnectorOnlyPort(Port port, Direction direction)
        {
            if (port == null)
            {
                return;
            }

            port.portName = string.Empty;
            port.AddToClassList("skill-node-connector-port");
            port.style.flexShrink = 0;
            port.style.flexGrow = 0;
            port.style.width = StyleKeyword.Auto;
            port.style.minWidth = StyleKeyword.Auto;
            port.style.maxWidth = StyleKeyword.Auto;
            port.style.height = RowHeight;
            port.style.minHeight = RowHeight;
            port.style.maxHeight = RowHeight;
            port.style.marginTop = 0;
            port.style.marginBottom = 0;
            port.style.paddingLeft = 0;
            port.style.paddingRight = 0;
            port.style.overflow = Overflow.Visible;
            port.style.alignItems = Align.Center;
            port.style.justifyContent = direction == Direction.Input ? Justify.FlexStart : Justify.FlexEnd;

            port.schedule.Execute(() => FixPortConnectorAppearance(port)).ExecuteLater(1);
            port.RegisterCallback<MouseLeaveEvent>(_ => SyncPortCap(port));
            port.RegisterCallback<AttachToPanelEvent>(_ => SyncPortCap(port));
        }

        private static void FixPortConnectorAppearance(Port port)
        {
            var typeLabel = port.Q<Label>(name: "type");
            if (typeLabel != null)
            {
                typeLabel.text = string.Empty;
                typeLabel.style.display = DisplayStyle.None;
                typeLabel.style.width = 0;
                typeLabel.style.minWidth = 0;
                typeLabel.style.maxWidth = 0;
                typeLabel.style.marginLeft = 0;
                typeLabel.style.marginRight = 0;
                typeLabel.style.paddingLeft = 0;
                typeLabel.style.paddingRight = 0;
            }

            SyncPortCap(port);
        }

        /// <summary>
        /// 未连线时 cap 透明（避免圈内黑点）；连线/悬停时由 Port.UpdateCapColor 着色。
        /// </summary>
        private static void SyncPortCap(Port port)
        {
            if (port == null)
            {
                return;
            }

            var cap = port.Q(name: "cap");
            if (cap == null)
            {
                return;
            }

            if (port.connected)
            {
                return;
            }

            cap.style.backgroundColor = new StyleColor(Color.clear);
        }

        private void SyncAllPortCaps()
        {
            foreach (var port in AllPorts())
            {
                SyncPortCap(port);
            }
        }

        public void RefreshPortVisibility()
        {
            if (_graphView == null || Model == null)
            {
                return;
            }

            var graph = _graphView.PresenterGraph;
            var isSelected = _graphView.IsNodeSelected(this);
            var wireDrag = _graphView.WireDrag;

            SetPortPinVisible(ExecInput, SkillPinVisibility.ShouldShowExecPorts(graph, Model.Id, isSelected, wireDrag));
            foreach (var execPort in _execOutputs.Values)
            {
                SetPortPinVisible(execPort, SkillPinVisibility.ShouldShowExecPorts(graph, Model.Id, isSelected, wireDrag));
            }

            foreach (var key in _paramOrder)
            {
                if (_paramInPorts.TryGetValue(key, out var inPort))
                {
                    SetPortPinVisible(
                        inPort,
                        SkillPinVisibility.ShouldShowParamPin(graph, Model.Id, key, "in", isSelected, wireDrag));
                }
            }

            SetPortPinVisible(
                PrimaryOutput,
                PrimaryOutput != null
                && SkillPinVisibility.ShouldShowPrimaryOutputPin(graph, Model.Id, isSelected, wireDrag));

            RefreshParamLabels();
            RefreshPorts();
            SyncAllPortCaps();
            schedule.Execute(() =>
            {
                SyncAllPortCaps();
                RefreshPorts();
            }).ExecuteLater(2);
        }

        private void SetRowVisible(string paramKey, bool visible)
        {
            if (!_paramRows.TryGetValue(paramKey, out var rowUi))
            {
                return;
            }

            rowUi.Row.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static void SetPortPinVisible(Port port, bool visible)
        {
            if (port == null)
            {
                return;
            }

            port.style.opacity = visible ? 1f : 0.15f;
            port.pickingMode = visible ? PickingMode.Position : PickingMode.Ignore;
        }

        public Port FindPort(SkillEdge edge, bool isOutput)
        {
            if (edge.EdgeKind == SkillEdgeKind.Exec)
            {
                return isOutput ? FindExecOutput(edge.Port) : ExecInput;
            }

            if (isOutput)
            {
                if (PrimaryOutput != null
                    && (string.IsNullOrEmpty(edge.SourceParam)
                        || IsValidOutputKey(edge.SourceParam)
                        || string.Equals(edge.SourceParam, _primaryOutputKey, StringComparison.Ordinal)))
                {
                    return PrimaryOutput;
                }

                return null;
            }

            if (!string.IsNullOrEmpty(edge.ToParam) && _paramInPorts.TryGetValue(edge.ToParam, out var inPort))
            {
                return inPort;
            }

            return null;
        }

        /// <summary>
        /// exec 出口：普通节点只有一个；多出口节点按 port 找，没写 port 的边按服务端默认出口（8000 = true，8002 = done）。
        /// </summary>
        public Port FindExecOutput(string port)
        {
            if (_execOutputs.Count <= 1)
            {
                return ExecOutput;
            }

            if (!string.IsNullOrEmpty(port) && _execOutputs.TryGetValue(port, out var named))
            {
                return named;
            }

            return _execOutputs.TryGetValue(_execDefaultOutput ?? "done", out var fallback) ? fallback : ExecOutput;
        }

        public IEnumerable<Port> AllPorts()
        {
            if (ExecInput != null) yield return ExecInput;
            foreach (var execPort in _execOutputs.Values) yield return execPort;
            if (PrimaryOutput != null) yield return PrimaryOutput;
            foreach (var p in _paramInPorts.Values) yield return p;
        }
    }
}
