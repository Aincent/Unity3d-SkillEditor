using System;
using System.Collections.Generic;
using System.Linq;
using SkillEditor.Data;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    public sealed class SkillInspectorView : VisualElement
    {
        private readonly SkillGraphPresenter _presenter;
        private readonly Action<SkillNodeView> _onNodeParamsChanged;
        private readonly ScrollView _scroll;
        private readonly VisualElement _content;
        private SkillNodeView _selectedNode;

        public SkillInspectorView(SkillGraphPresenter presenter, Action<SkillNodeView> onNodeParamsChanged = null)
        {
            _presenter = presenter;
            _onNodeParamsChanged = onNodeParamsChanged;
            style.flexGrow = 1;

            _scroll = new ScrollView(ScrollViewMode.Vertical);
            _scroll.style.flexGrow = 1;
            _content = new VisualElement();
            _scroll.Add(_content);
            Add(_scroll);
        }

        public void BindNode(SkillNodeView nodeView)
        {
            _selectedNode = nodeView;
            Rebuild();
        }

        public void RebuildSkillInfo(string skillId, string desc, Action<string, string> onChanged)
        {
            _selectedNode = null;
            _content.Clear();

            var title = new Label("技能基础信息") { style = { unityFontStyleAndWeight = FontStyle.Bold } };
            _content.Add(title);

            var idField = new TextField("技能 id") { value = skillId ?? string.Empty };
            var descField = new TextField("技能描述") { value = desc ?? string.Empty };
            idField.RegisterValueChangedCallback(evt => onChanged?.Invoke(evt.newValue, descField.value));
            descField.RegisterValueChangedCallback(evt => onChanged?.Invoke(idField.value, evt.newValue));
            _content.Add(idField);
            _content.Add(descField);
        }

        private void Rebuild()
        {
            _content.Clear();
            if (_selectedNode == null)
            {
                _content.Add(new Label("未选中节点"));
                return;
            }

            var model = _selectedNode.Model;
            _presenter.Catalog.TryGetValue(model.ActionType, out var def);
            var header = new Label((def != null ? def.DisplayName : model.ActionType.ToString()) + " (" + model.Id + ")")
            {
                style = { unityFontStyleAndWeight = FontStyle.Bold, marginBottom = 6 },
            };
            _content.Add(header);

            if (def?.Params == null)
            {
                return;
            }

            foreach (var pair in def.Params)
            {
                if (!IsVisible(model, pair.Value))
                {
                    continue;
                }

                DrawParamField(model, def, pair.Key, pair.Value);
            }
        }

        public void BindDataEdge(SkillEdge edge, SkillGraphPresenter presenter, SkillGraphView graphView, Action onChanged)
        {
            _selectedNode = null;
            _content.Clear();
            if (edge == null || presenter?.Graph == null)
            {
                _content.Add(new Label("未选中 data 边"));
                return;
            }

            if (!presenter.Graph.Nodes.TryGetValue(edge.FromId, out var fromNode)
                || !presenter.Graph.Nodes.TryGetValue(edge.ToId, out var toNode))
            {
                _content.Add(new Label("data 边节点无效"));
                return;
            }

            presenter.Catalog.TryGetValue(fromNode.ActionType, out var fromDef);
            presenter.Catalog.TryGetValue(toNode.ActionType, out var toDef);

            var link = presenter.Graph.FindDataLink(edge.FromId, edge.ToId, edge.ToParam) ?? edge;

            _content.Add(new Label("Data 连线") { style = { unityFontStyleAndWeight = FontStyle.Bold, marginBottom = 6 } });
            _content.Add(new Label($"{link.FromId} → {link.ToId}.{link.ToParam ?? "?"}")
            {
                style = { marginBottom = 8, whiteSpace = WhiteSpace.Normal },
            });

            var outputSpecs = ActionOutputRegistry.GetOutputs(fromDef).ToList();
            var outputLabels = outputSpecs.Select(o => FormatOutputLabel(o)).ToList();
            if (outputLabels.Count == 0)
            {
                outputLabels.Add("result");
            }

            var currentOut = string.IsNullOrEmpty(link.SourceParam)
                ? ActionOutputRegistry.GetDefaultOutputKey(fromDef)
                : link.SourceParam;
            var currentLabel = FormatOutputLabel(currentOut, outputSpecs);
            if (!outputLabels.Contains(currentLabel))
            {
                outputLabels.Insert(0, currentLabel);
            }

            var outIndex = outputLabels.IndexOf(currentLabel);
            if (outIndex < 0)
            {
                outIndex = 0;
            }

            var outPopup = new PopupField<string>("Out (cache 字段)", outputLabels, outIndex);
            outPopup.RegisterValueChangedCallback(evt =>
            {
                presenter.RecordUndoSnapshot();
                var selectedKey = ParseOutputKeyFromLabel(evt.newValue);
                var model = presenter.Graph.UpsertDataLink(
                    link.FromId,
                    link.ToId,
                    link.ToParam,
                    selectedKey);
                graphView?.SyncDataEdgeUserData(link.FromId, link.ToId, link.ToParam, model);
                onChanged?.Invoke();
                graphView?.ApplyValidationResult(presenter.Validate());
            });
            _content.Add(outPopup);

            var inLabel = link.ToParam ?? string.Empty;
            if (toDef?.Params != null && toDef.Params.TryGetValue(inLabel, out var inSpec))
            {
                _content.Add(new Label($"In: {inLabel} ({inSpec.PinType})") { style = { marginTop = 6 } });
            }
            else
            {
                _content.Add(new Label($"In: {inLabel}") { style = { marginTop = 6 } });
            }

            if (outputSpecs.Count > 1)
            {
                _content.Add(new Label("提示：节点上仅显示主 Return 引脚；次要 out 字段在此选择。")
                {
                    style =
                    {
                        marginTop = 8,
                        whiteSpace = WhiteSpace.Normal,
                        color = new StyleColor(new Color(0.65f, 0.72f, 0.82f)),
                    },
                });
            }
        }

        private static string FormatOutputLabel(ActionOutputSpec spec)
        {
            if (spec == null || string.IsNullOrEmpty(spec.Key))
            {
                return "result";
            }

            return string.IsNullOrEmpty(spec.Type)
                ? spec.Key
                : spec.Key + " (" + spec.Type + ")";
        }

        private static string FormatOutputLabel(string key, IReadOnlyList<ActionOutputSpec> specs)
        {
            if (specs != null)
            {
                foreach (var spec in specs)
                {
                    if (string.Equals(spec.Key, key, StringComparison.Ordinal))
                    {
                        return FormatOutputLabel(spec);
                    }
                }
            }

            return key ?? "result";
        }

        private static string ParseOutputKeyFromLabel(string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return string.Empty;
            }

            var paren = label.IndexOf(" (", StringComparison.Ordinal);
            return paren > 0 ? label.Substring(0, paren) : label;
        }

        private void DrawParamField(SkillNode model, ActionDefinition def, string key, ActionParamSpec spec)
        {
            var schema = _presenter?.Schema ?? new ActionCatalogSchema();
            var resolved = ParamSpecResolver.Resolve(spec, schema);
            var label = ActionCatalogLoader.GetParamDisplayName(def, key);
            if (spec != null && spec.Required)
            {
                label += " *";
            }

            if (spec != null && spec.IsConnectOnly)
            {
                // 实体 / 实体列表只能连线。
                _content.Add(new Label($"{label}: {spec.PinType}（只能连线）")
                {
                    tooltip = spec.Tip,
                    style = { opacity = 0.7f, marginTop = 2, marginBottom = 2 },
                });
                return;
            }

            EnsureParamDefault(model, key, resolved);
            var firstNew = _content.childCount;
            DrawParamEditor(model, def, key, spec, resolved, label);
            if (!string.IsNullOrEmpty(spec?.Tip))
            {
                for (var i = firstNew; i < _content.childCount; i++)
                {
                    _content[i].tooltip = spec.Tip;
                }
            }
        }

        private void DrawParamEditor(
            SkillNode model,
            ActionDefinition def,
            string key,
            ActionParamSpec spec,
            ResolvedParamSpec resolved,
            string label)
        {
            switch (resolved.Type)
            {
                case "any":
                case "json":
                    var current = Get(model, key);
                    var anyField = new TextField(label)
                    {
                        value = current == null
                            ? string.Empty
                            : current is string currentText
                                ? currentText
                                : Newtonsoft.Json.JsonConvert.SerializeObject(current),
                    };
                    RegisterParamUndoOnFocus(anyField);
                    anyField.RegisterValueChangedCallback(evt =>
                        ApplyParamChange(model, def, key, SkillNodeView.ParseAnyValue(evt.newValue)));
                    _content.Add(anyField);
                    break;
                case "bool":
                    var toggle = new Toggle(label) { value = Convert.ToBoolean(Get(model, key)) };
                    toggle.RegisterValueChangedCallback(evt =>
                    {
                        _presenter?.RecordUndoSnapshot();
                        ApplyParamChange(model, def, key, evt.newValue);
                    });
                    _content.Add(toggle);
                    break;
                case "int":
                    var intField = new IntegerField(label) { value = Convert.ToInt32(Get(model, key) ?? 0) };
                    RegisterParamUndoOnFocus(intField);
                    intField.RegisterValueChangedCallback(evt => ApplyParamChange(model, def, key, evt.newValue));
                    _content.Add(intField);
                    break;
                case "number":
                    var numField = new TextField(label) { value = Convert.ToString(Get(model, key) ?? "0") };
                    RegisterParamUndoOnFocus(numField);
                    numField.RegisterValueChangedCallback(evt =>
                    {
                        if (double.TryParse(evt.newValue, System.Globalization.NumberStyles.Any,
                                System.Globalization.CultureInfo.InvariantCulture, out var d))
                        {
                            ApplyParamChange(model, def, key, d);
                        }
                    });
                    _content.Add(numField);
                    break;
                case "enum":
                    DrawEnumField(model, def, key, spec, label);
                    break;
                case "list_int":
                case "list_number":
                case "list_string":
                    DrawListField(model, def, key, label, resolved);
                    break;
                default:
                    var textField = new TextField(label) { value = Convert.ToString(Get(model, key) ?? string.Empty) };
                    RegisterParamUndoOnFocus(textField);
                    textField.RegisterValueChangedCallback(evt => ApplyParamChange(model, def, key, evt.newValue));
                    _content.Add(textField);
                    break;
            }
        }

        private static void EnsureParamDefault(SkillNode model, string key, ResolvedParamSpec resolved)
        {
            if (model.Params.ContainsKey(key))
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
                model.Params[key] = resolved.Default ?? ListParamHelper.CreateEmptyList(resolved.Type);
            }
        }

        private void DrawListField(
            SkillNode model,
            ActionDefinition def,
            string key,
            string label,
            ResolvedParamSpec resolved)
        {
            var joinSep = resolved.Separators.Count > 0 ? resolved.Separators[0] : "|";
            var listField = new TextField(label)
            {
                value = ListParamHelper.Format(Get(model, key) ?? resolved.Default, resolved.Type, joinSep),
            };
            if (!string.IsNullOrEmpty(resolved.Placeholder))
            {
                SkillTextFieldHelper.ApplyPlaceholder(listField, resolved.Placeholder);
            }

            RegisterParamUndoOnFocus(listField);
            listField.RegisterValueChangedCallback(evt =>
            {
                var parsed = ListParamHelper.Parse(
                    evt.newValue,
                    resolved.Type,
                    resolved.Separators,
                    out _);
                ApplyParamChange(model, def, key, parsed);
            });
            _content.Add(listField);
        }

        private void DrawEnumField(SkillNode model, ActionDefinition def, string key, ActionParamSpec spec, string label)
        {
            if (spec.OptionsMap == null || spec.OptionsMap.Count == 0)
            {
                if (spec.Options != null && spec.Options.Count > 0)
                {
                    var current = Convert.ToString(Get(model, key) ?? spec.Default ?? spec.Options[0]);
                    var optionIndex = spec.Options.IndexOf(current);
                    if (optionIndex < 0)
                    {
                        optionIndex = 0;
                    }

                    var optionsPopup = new PopupField<string>(label, spec.Options, optionIndex);
                    optionsPopup.RegisterValueChangedCallback(evt =>
                    {
                        _presenter?.RecordUndoSnapshot();
                        ApplyParamChange(model, def, key, evt.newValue);
                    });
                    _content.Add(optionsPopup);
                    return;
                }

                var textField = new TextField(label) { value = Convert.ToString(Get(model, key) ?? string.Empty) };
                RegisterParamUndoOnFocus(textField);
                textField.RegisterValueChangedCallback(evt => ApplyParamChange(model, def, key, evt.newValue));
                _content.Add(textField);
                return;
            }

            var labels = spec.OptionsMap.Values.ToList();
            var index = ActionCatalogLoader.ResolveEnumIndex(spec, Get(model, key));

            var popup = new PopupField<string>(label, labels, index);
            popup.RegisterValueChangedCallback(evt =>
            {
                var stored = ActionCatalogLoader.ResolveEnumStoredValue(spec, evt.newValue);
                if (stored != null)
                {
                    _presenter?.RecordUndoSnapshot();
                    ApplyParamChange(model, def, key, stored);
                }
            });
            _content.Add(popup);
        }

        private void RegisterParamUndoOnFocus(VisualElement field)
        {
            field.RegisterCallback<FocusInEvent>(_ => _presenter?.RecordUndoSnapshot());
        }

        private static bool IsVisible(SkillNode model, ActionParamSpec spec)
        {
            if (spec?.VisibleIf == null || string.IsNullOrEmpty(spec.VisibleIf.Param))
            {
                return true;
            }

            var current = model.Params.ContainsKey(spec.VisibleIf.Param)
                ? model.Params[spec.VisibleIf.Param]
                : null;
            return Equals(current, spec.VisibleIf.EqualsValue);
        }

        private static object Get(SkillNode model, string key)
        {
            return model.Params.ContainsKey(key) ? model.Params[key] : null;
        }

        private static void Set(SkillNode model, string key, object value)
        {
            if (value == null)
            {
                model.Params.Remove(key);
                return;
            }

            model.Params[key] = value;
        }

        private void ApplyParamChange(SkillNode model, ActionDefinition def, string key, object value)
        {
            Set(model, key, value);
            NotifyNodeParamsChanged();
            if (def?.Params != null && def.Params.Values.Any(spec =>
                    spec?.VisibleIf != null && spec.VisibleIf.Param == key))
            {
                Rebuild();
            }
        }

        private void NotifyNodeParamsChanged()
        {
            _selectedNode?.RefreshParamLabels();
            _onNodeParamsChanged?.Invoke(_selectedNode);
        }
    }
}
