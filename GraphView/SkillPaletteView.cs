using System;
using SkillEditor.Data;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    public sealed class SkillPaletteView : VisualElement
    {
        private readonly SkillGraphPresenter _presenter;
        private readonly Action<int> _onActionClicked;
        private readonly ScrollView _scroll;
        private string _searchText = string.Empty;

        public SkillPaletteView(SkillGraphPresenter presenter, Action<int> onActionClicked)
        {
            _presenter = presenter;
            _onActionClicked = onActionClicked;
            style.width = 260;
            style.flexShrink = 0;

            var title = new Label("Action Palette") { style = { unityFontStyleAndWeight = FontStyle.Bold, marginBottom = 4 } };
            Add(title);

            var searchField = new TextField { value = string.Empty };
            searchField.style.marginBottom = 4;
            searchField.RegisterValueChangedCallback(evt =>
            {
                _searchText = evt.newValue ?? string.Empty;
                Rebuild();
            });
            Add(searchField);

            var hint = new Label("点击或拖拽到画布创建节点")
            {
                style =
                {
                    fontSize = 10,
                    color = new StyleColor(new Color(0.65f, 0.68f, 0.72f)),
                    marginBottom = 4,
                    whiteSpace = WhiteSpace.Normal,
                },
            };
            Add(hint);

            _scroll = new ScrollView(ScrollViewMode.Vertical) { style = { flexGrow = 1 } };
            Add(_scroll);
            Rebuild();
        }

        public void Rebuild()
        {
            _scroll.Clear();
            var filter = (_searchText ?? string.Empty).Trim();
            foreach (var group in _presenter.BuildPaletteGroups())
            {
                var visibleActions = new System.Collections.Generic.List<ActionDefinition>();
                foreach (var def in group.actions)
                {
                    if (string.IsNullOrEmpty(filter)
                        || def.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                        || def.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                        || def.ActionType.ToString().IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        visibleActions.Add(def);
                    }
                }

                if (visibleActions.Count == 0)
                {
                    continue;
                }

                _scroll.Add(new Label(group.path) { style = { unityFontStyleAndWeight = FontStyle.Bold, marginTop = 6 } });
                foreach (var def in visibleActions)
                {
                    var actionType = def.ActionType;
                    var btn = new Button(() => _onActionClicked?.Invoke(actionType))
                    {
                        text = def.DisplayName,
                    };
                    btn.style.unityTextAlign = TextAnchor.MiddleLeft;
                    RegisterDragSource(btn, actionType, def.DisplayName);
                    _scroll.Add(btn);
                }
            }
        }

        private static void RegisterDragSource(Button button, int actionType, string displayName)
        {
            Vector2? dragStart = null;

            button.RegisterCallback<MouseDownEvent>(evt =>
            {
                if (evt.button == 0)
                {
                    dragStart = evt.mousePosition;
                }
            });

            button.RegisterCallback<MouseMoveEvent>(evt =>
            {
                if (dragStart == null)
                {
                    return;
                }

                if ((evt.mousePosition - dragStart.Value).magnitude < 6f)
                {
                    return;
                }

                dragStart = null;
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.SetGenericData(SkillGraphView.DragActionTypeKey, actionType);
                DragAndDrop.StartDrag(displayName);
                evt.StopPropagation();
            });

            button.RegisterCallback<MouseUpEvent>(_ => dragStart = null);
        }
    }
}
