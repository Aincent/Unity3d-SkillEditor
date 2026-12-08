using System.Collections.Generic;
using SkillEditor.Data;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;

namespace SkillEditor.GraphView
{
    public sealed class SkillGraphSearchProvider : ScriptableObject, ISearchWindowProvider
    {
        internal static SkillGraphView ActiveGraphView { get; set; }
        internal static SkillGraphPresenter ActivePresenter { get; set; }
        internal static SkillPortMeta PendingConnectPort { get; set; }
        internal static Direction PendingConnectDirection { get; set; } = Direction.Output;

        public static SkillGraphSearchProvider Create(SkillGraphView graphView, SkillGraphPresenter presenter)
        {
            ActiveGraphView = graphView;
            ActivePresenter = presenter;
            return CreateInstance<SkillGraphSearchProvider>();
        }

        public List<SearchTreeEntry> CreateSearchTree(SearchWindowContext context)
        {
            var tree = new List<SearchTreeEntry>
            {
                new SearchTreeGroupEntry(new GUIContent("Create Node"), 0),
            };

            var presenter = ActivePresenter;
            if (presenter == null)
            {
                return tree;
            }

            foreach (var group in presenter.BuildPaletteGroups())
            {
                var visibleActions = new List<ActionDefinition>();
                foreach (var def in group.actions)
                {
                    if (MatchesPinFilter(def))
                    {
                        visibleActions.Add(def);
                    }
                }

                if (visibleActions.Count == 0)
                {
                    continue;
                }

                tree.Add(new SearchTreeGroupEntry(new GUIContent(group.path), 1));
                foreach (var def in visibleActions)
                {
                    tree.Add(new SearchTreeEntry(new GUIContent(def.DisplayName))
                    {
                        level = 2,
                        userData = def.ActionType,
                    });
                }
            }

            if (tree.Count == 1)
            {
                foreach (var group in presenter.BuildPaletteGroups())
                {
                    tree.Add(new SearchTreeGroupEntry(new GUIContent(group.path), 1));
                    foreach (var def in group.actions)
                    {
                        tree.Add(new SearchTreeEntry(new GUIContent(def.DisplayName))
                        {
                            level = 2,
                            userData = def.ActionType,
                        });
                    }
                }
            }

            return tree;
        }

        public bool OnSelectEntry(SearchTreeEntry searchTreeEntry, SearchWindowContext context)
        {
            if (!TryGetActionType(searchTreeEntry, out var actionType))
            {
                return false;
            }

            var graphView = ActiveGraphView;
            if (graphView == null || ActivePresenter == null)
            {
                Debug.LogWarning("[SkillEditor] SearchProvider 引用丢失，无法创建节点。");
                return false;
            }

            var connectFrom = PendingConnectPort;
            graphView.CreateNodeAt(actionType, graphView.PendingSpawnPosition, connectFrom);
            PendingConnectPort = null;
            return true;
        }

        private static bool MatchesPinFilter(ActionDefinition def)
        {
            var port = PendingConnectPort;
            if (port == null || def == null)
            {
                return true;
            }

            if (port.Role == SkillPortRole.Exec)
            {
                return true;
            }

            if (port.Role == SkillPortRole.DataOut)
            {
                foreach (var pair in def.Params ?? new Dictionary<string, ActionParamSpec>())
                {
                    if (pair.Value == null || pair.Value.Static)
                    {
                        continue;
                    }

                    var candidate = new SkillPortMeta
                    {
                        Role = SkillPortRole.DataIn,
                        ParamKey = pair.Key,
                        ParamType = pair.Value.PinType,
                    };
                    if (SkillPortTypes.PickOutputKey(port, candidate) != null)
                    {
                        return true;
                    }
                }

                return false;
            }

            if (port.Role == SkillPortRole.DataIn)
            {
                var outputKeys = ActionOutputRegistry.GetOutputKeys(def);
                foreach (var key in outputKeys)
                {
                    var outType = ActionOutputRegistry.ResolveOutputPortType(def, key);
                    if (PortTypes.IsChoiceInput(port.ParamKey) && PortTypes.IsEntityType(outType))
                    {
                        continue;
                    }

                    if (SkillPortTypes.AreDataTypesCompatible(outType, port.ParamType))
                    {
                        return true;
                    }
                }

                return false;
            }

            return true;
        }

        private static bool TryGetActionType(SearchTreeEntry entry, out int actionType)
        {
            actionType = 0;
            if (entry?.userData == null)
            {
                return false;
            }

            switch (entry.userData)
            {
                case int value:
                    actionType = value;
                    return true;
                case long value:
                    actionType = (int)value;
                    return true;
                default:
                    return int.TryParse(entry.userData.ToString(), out actionType);
            }
        }
    }
}
