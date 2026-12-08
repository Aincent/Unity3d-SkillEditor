using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkillEditor.Data;
using SkillEditor.Editor;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    public sealed class SkillEditorWindow : EditorWindow
    {
        private const string CatalogAssetPath = "Assets/Editor/SkillEditor/Config/action_catalog.json";

        private readonly SkillGraphPresenter _presenter = new SkillGraphPresenter();
        private SkillGraphView _graphView;
        private SkillGraphSearchProvider _searchProvider;
        private SkillInspectorView _inspector;
        private SkillPaletteView _palette;

        private readonly List<string> _consoleLines = new List<string>();
        private readonly List<ConsoleEntry> _consoleEntries = new List<ConsoleEntry>();
        private ScrollView _consoleScroll;
        private TextField _consoleTextField;
        private VisualElement _runContextPanel;

        private Dictionary<string, ExcelSkillRow> _excelSkills = new Dictionary<string, ExcelSkillRow>();
        private string _excelPath = string.Empty;
        private string _selectedExcelSkillId;
        private string _skillSearch = "30001";
        private string _skillDesc = string.Empty;
        private bool _restoringState;
        private bool _suppressSkillPopupCallback;
        private bool _frameAllAfterGraphSync;

        private bool _showRunContext;
        private int _runSkillLevel = 1;
        private int _runStepIndex;
        private int _runTickCount = 1;
        private int _runSeed;
        private string _runCasterAttrs = "{\"hp\":1000,\"atk\":120}";
        private string _runTargetAttrs = "{\"hp\":800,\"atk\":90}";
        private string _runConfig = "{\"SkillParam\":{\"30001\":{\"baseRate\":120,\"atkCoeff\":1.35}}}";

        [MenuItem("Workflow/技能编辑器")]
        public static void Open()
        {
            var window = GetWindow<SkillEditorWindow>("Skill Editor");
            window.minSize = new Vector2(1200, 700);
            window.Show();
        }

        private void OnEnable()
        {
            try
            {
                _presenter.LoadCatalog(CatalogAssetPath);
            }
            catch (Exception ex)
            {
                Debug.LogError("[SkillEditor] " + ex.Message);
            }

            _presenter.GraphLoaded += OnPresenterGraphLoaded;
        }

        private void OnDisable()
        {
            _presenter.GraphLoaded -= OnPresenterGraphLoaded;
            SaveEditorState();
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            rootVisualElement.style.flexDirection = FlexDirection.Column;

            BuildToolbar();
            BuildMainArea();
            BuildConsole();

            RestoreEditorState();
            if (_excelSkills.Count == 0)
            {
                TryLoadDefaultJson();
            }

            SyncGraphViewToPresenter();
        }

        private void BuildToolbar()
        {
            var toolbar = new Toolbar();
            toolbar.Add(CreateToolbarButton("New", NewGraph));
            toolbar.Add(CreateToolbarButton("Validate", RunValidate));
            toolbar.Add(CreateToolbarButton("Run", RunSimulate));
            toolbar.Add(CreateToolbarButton("Export JSON", ExportJson));
            toolbar.Add(CreateToolbarButton("Import JSON", ImportJson));
            toolbar.Add(CreateToolbarButton("Export Case", ExportCase));
            toolbar.Add(CreateToolbarButton("Quick Save", QuickSave));
            toolbar.Add(CreateToolbarButton("Refresh Catalog", RefreshCatalog));
            toolbar.Add(CreateToolbarButton("Frame All", () => _graphView?.FrameAllNodes()));
            toolbar.Add(CreateToolbarButton("Frame Selection (F)", () => _graphView?.FrameSelectedNodes()));
            toolbar.Add(CreateToolbarButton("Align Left", () => _graphView?.AlignSelectionLeft()));
            toolbar.Add(CreateToolbarButton("Align Top", () => _graphView?.AlignSelectionTop()));
            toolbar.Add(CreateToolbarButton("Add Comment", () => _graphView?.AddCommentAtMouse()));
            rootVisualElement.Add(toolbar);
        }

        private static ToolbarButton CreateToolbarButton(string text, Action action)
        {
            var btn = new ToolbarButton(action) { text = text };
            return btn;
        }

        private void BuildMainArea()
        {
            var row = new VisualElement
            {
                style =
                {
                    flexGrow = 1,
                    flexDirection = FlexDirection.Row,
                },
            };
            rootVisualElement.Add(row);

            _graphView = new SkillGraphView(_presenter, _presenter.Catalog)
            {
                style = { flexGrow = 1 },
            };
            _graphView.GraphChanged += MarkGraphDirty;
            _graphView.SelectionContextChanged += OnGraphSelectionContextChanged;

            _palette = new SkillPaletteView(_presenter, actionType =>
            {
                _graphView.CreateNodeAt(actionType, _graphView.GetContentLocalMousePosition());
                MarkGraphDirty();
            });
            row.Add(_palette);
            row.Add(_graphView);

            _searchProvider = SkillGraphSearchProvider.Create(_graphView, _presenter);
            _graphView.BindSearchProvider(_searchProvider);

            var inspectorHost = new VisualElement
            {
                style =
                {
                    width = 340,
                    flexShrink = 0,
                    flexDirection = FlexDirection.Column,
                },
            };
            row.Add(inspectorHost);

            BuildExcelPanel(inspectorHost);

            _inspector = new SkillInspectorView(_presenter, _ =>
            {
                _graphView?.RefreshAllParamLabels();
                MarkGraphDirty();
            });
            inspectorHost.Add(_inspector);
            RefreshInspectorSkillInfo();
        }

        private void BuildExcelPanel(VisualElement parent)
        {
            var box = new VisualElement
            {
                style =
                {
                    marginBottom = 8,
                    paddingLeft = 6,
                    paddingRight = 6,
                    paddingTop = 4,
                    paddingBottom = 4,
                    borderBottomWidth = 1,
                    borderBottomColor = new Color(0.3f, 0.3f, 0.3f),
                },
            };
            parent.Add(box);

            box.Add(new Label("Excel 工具") { style = { unityFontStyleAndWeight = FontStyle.Bold } });

            var row1 = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            row1.Add(new Button(SelectExcel) { text = "选择 Excel" });
            row1.Add(new Button(() =>
            {
                if (File.Exists(_excelPath))
                {
                    EditorUtility.RevealInFinder(_excelPath);
                }
            }) { text = "打开 Excel" });
            box.Add(row1);

            var excelField = new TextField("Excel 路径") { value = _excelPath };
            excelField.RegisterValueChangedCallback(evt =>
            {
                _excelPath = evt.newValue ?? string.Empty;
                if (File.Exists(_excelPath))
                {
                    LoadExcel(_excelPath);
                }

                SaveEditorState();
            });
            box.Add(excelField);

            var searchRow = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var searchField = new TextField("搜索技能") { value = _skillSearch, style = { flexGrow = 1 } };
            searchField.RegisterValueChangedCallback(evt => _skillSearch = evt.newValue);
            searchRow.Add(searchField);
            searchRow.Add(new Button(SelectSkillBySearch) { text = "查找" });
            box.Add(searchRow);

            var skillPopup = new PopupField<string>("选择技能", new List<string>(), 0);
            skillPopup.RegisterValueChangedCallback(evt =>
            {
                if (_suppressSkillPopupCallback
                    || string.IsNullOrEmpty(evt.newValue)
                    || evt.newValue == "(无)")
                {
                    return;
                }

                LoadSkillFromExcel(evt.newValue);
            });
            skillPopup.name = "skill-popup";
            box.Add(skillPopup);

            var saveBtn = new Button(() => SaveSkillToExcel()) { text = "保存技能到 Excel" };
            saveBtn.style.height = 28;
            saveBtn.style.marginTop = 6;
            box.Add(saveBtn);
        }

        private void RefreshSkillPopup()
        {
            var popup = rootVisualElement.Q<PopupField<string>>("skill-popup");
            if (popup == null)
            {
                return;
            }

            var ids = _excelSkills.Keys.OrderBy(id => id).ToList();
            if (ids.Count == 0)
            {
                ids.Add("(无)");
            }

            var current = _presenter?.Graph?.SkillId;
            if (string.IsNullOrEmpty(current))
            {
                current = _selectedExcelSkillId;
            }

            if (string.IsNullOrEmpty(current) || !ids.Contains(current))
            {
                current = ids[0];
            }

            _suppressSkillPopupCallback = true;
            try
            {
                popup.choices = ids;
                popup.SetValueWithoutNotify(ids.Contains(current) ? current : ids[0]);
            }
            finally
            {
                _suppressSkillPopupCallback = false;
            }
        }

        private void BuildConsole()
        {
            var consoleRoot = new VisualElement
            {
                style =
                {
                    height = 160,
                    flexShrink = 0,
                    borderTopWidth = 1,
                    borderTopColor = new Color(0.25f, 0.25f, 0.25f),
                },
            };
            rootVisualElement.Add(consoleRoot);

            var header = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            header.Add(new Label("Console") { style = { unityFontStyleAndWeight = FontStyle.Bold, marginRight = 8 } });
            header.Add(CreateConsoleButton("Copy All", CopyConsoleToClipboard));
            header.Add(CreateConsoleButton("Clear", ClearConsole));
            var runToggle = new Toggle("Run Context") { value = _showRunContext };
            runToggle.RegisterValueChangedCallback(evt =>
            {
                _showRunContext = evt.newValue;
                _runContextPanel.style.display = _showRunContext ? DisplayStyle.Flex : DisplayStyle.None;
            });
            header.Add(runToggle);
            consoleRoot.Add(header);

            _runContextPanel = new VisualElement { style = { display = DisplayStyle.None } };
            var skillLevel = new IntegerField("skillLevel") { value = _runSkillLevel };
            skillLevel.RegisterValueChangedCallback(evt => _runSkillLevel = evt.newValue);
            _runContextPanel.Add(skillLevel);
            var stepIndex = new IntegerField("stepIndex") { value = _runStepIndex };
            stepIndex.RegisterValueChangedCallback(evt => _runStepIndex = evt.newValue);
            _runContextPanel.Add(stepIndex);
            var tickCount = new IntegerField("tickCount") { value = _runTickCount };
            tickCount.RegisterValueChangedCallback(evt => _runTickCount = evt.newValue);
            _runContextPanel.Add(tickCount);
            var seed = new IntegerField("seed") { value = _runSeed };
            seed.RegisterValueChangedCallback(evt => _runSeed = evt.newValue);
            _runContextPanel.Add(seed);
            var caster = new TextField("caster.attrs JSON") { value = _runCasterAttrs };
            caster.RegisterValueChangedCallback(evt => _runCasterAttrs = evt.newValue);
            _runContextPanel.Add(caster);
            var target = new TextField("target.attrs JSON") { value = _runTargetAttrs };
            target.RegisterValueChangedCallback(evt => _runTargetAttrs = evt.newValue);
            _runContextPanel.Add(target);
            var config = new TextField("config JSON") { value = _runConfig };
            config.RegisterValueChangedCallback(evt => _runConfig = evt.newValue);
            _runContextPanel.Add(config);
            consoleRoot.Add(_runContextPanel);

            _consoleScroll = new ScrollView(ScrollViewMode.Vertical) { style = { flexGrow = 1 } };
            consoleRoot.Add(_consoleScroll);
            RefreshConsole();
        }

        private static Button CreateConsoleButton(string text, Action action)
        {
            var btn = new Button(action) { text = text };
            btn.style.height = 18;
            btn.style.marginRight = 4;
            btn.style.paddingLeft = 6;
            btn.style.paddingRight = 6;
            return btn;
        }

        private void CopyConsoleToClipboard()
        {
            var text = BuildConsoleText();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            EditorGUIUtility.systemCopyBuffer = text;
            ShowNotification(new GUIContent("Console copied"));
        }

        private void SelectAllConsoleText()
        {
            if (_consoleTextField == null)
            {
                return;
            }

            _consoleTextField.Focus();
            _consoleTextField.SelectAll();
        }

        private void FocusNodeFromConsoleSelection()
        {
            if (_consoleTextField == null)
            {
                return;
            }

            var selected = GetConsoleSelectedText();
            var text = !string.IsNullOrEmpty(selected) ? selected : _consoleTextField.value;
            var nodeId = SkillValidationParser.TryExtractNodeId(text);
            if (!string.IsNullOrEmpty(nodeId))
            {
                _graphView?.FocusNode(nodeId);
            }
        }

        private string GetConsoleSelectedText()
        {
            return GetTextFieldSelectedText(_consoleTextField);
        }

        private static string GetTextFieldSelectedText(TextField field)
        {
            if (field == null || string.IsNullOrEmpty(field.value))
            {
                return string.Empty;
            }

            var start = Math.Min(field.selectIndex, field.cursorIndex);
            var end = Math.Max(field.selectIndex, field.cursorIndex);
            if (end <= start)
            {
                return string.Empty;
            }

            return field.value.Substring(start, end - start);
        }

        private static bool HasTextFieldSelection(TextField field)
        {
            return field != null && field.selectIndex != field.cursorIndex;
        }

        private void ClearConsole()
        {
            _consoleLines.Clear();
            _consoleEntries.Clear();
            RefreshConsole();
        }

        private string BuildConsoleText()
        {
            return string.Join("\n", _consoleEntries.Select(e => e.Text ?? string.Empty));
        }

        private static void StyleConsoleTextField(TextField field, bool multiline)
        {
            field.isReadOnly = true;
            field.multiline = multiline;
            field.style.flexGrow = 1;
            field.style.flexShrink = 1;
            field.style.minWidth = 0;
            field.style.whiteSpace = WhiteSpace.Normal;
            field.style.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
            field.style.color = new Color(0.88f, 0.9f, 0.94f);
            field.style.borderTopWidth = 0;
            field.style.borderBottomWidth = 0;
            field.style.borderLeftWidth = 0;
            field.style.borderRightWidth = 0;
            field.style.paddingTop = 2;
            field.style.paddingBottom = 2;
            field.style.paddingLeft = 4;
            field.style.paddingRight = 4;
            field.style.marginTop = 0;
            field.style.marginBottom = 0;

            var input = field.Q(className: "unity-text-input");
            if (input != null)
            {
                input.style.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
                input.style.borderTopWidth = 0;
                input.style.borderBottomWidth = 0;
                input.style.borderLeftWidth = 0;
                input.style.borderRightWidth = 0;
                input.style.paddingTop = 2;
                input.style.paddingBottom = 2;
            }
        }

        private void OnGraphSelectionContextChanged(SkillNodeView nodeView, Edge edge)
        {
            if (nodeView != null)
            {
                _inspector.BindNode(nodeView);
                return;
            }

            if (edge?.userData is SkillEdge skillEdge && skillEdge.EdgeKind == SkillEdgeKind.Data)
            {
                var canonical = _presenter.Graph.FindDataLink(
                    skillEdge.FromId,
                    skillEdge.ToId,
                    skillEdge.ToParam) ?? skillEdge;
                if (!ReferenceEquals(canonical, skillEdge))
                {
                    edge.userData = canonical;
                }

                _inspector.BindDataEdge(canonical, _presenter, _graphView, () =>
                {
                    MarkGraphDirty();
                    _graphView?.RefreshEdgeDecorationsPublic();
                    _graphView?.RefreshAllParamLabels();
                });
                return;
            }

            RefreshInspectorSkillInfo();
        }

        private void RefreshInspectorSkillInfo()
        {
            _inspector.RebuildSkillInfo(
                _presenter.Graph.SkillId,
                _skillDesc,
                (id, desc) =>
                {
                    _presenter.Graph.SkillId = id?.Trim() ?? string.Empty;
                    _skillDesc = desc ?? string.Empty;
                    SaveEditorState();
                });
        }

        private void OnPresenterGraphLoaded()
        {
            SyncGraphViewToPresenter();
        }

        private void SyncGraphViewToPresenter()
        {
            if (_graphView == null)
            {
                return;
            }

            _graphView.SetRebuilding(true);
            _graphView.RebuildFromModel(_presenter.Graph);
            _graphView.SetRebuilding(false);
            RefreshInspectorSkillInfo();
            RefreshSkillPopup();

            if (_frameAllAfterGraphSync && _presenter.Graph.Nodes.Count > 0)
            {
                _graphView.schedule.Execute(_graphView.FrameAllNodes).ExecuteLater(50);
            }

            _frameAllAfterGraphSync = false;
        }

        private void MarkGraphDirty()
        {
            SaveEditorState();
        }

        private void NewGraph()
        {
            _presenter.SetGraph(new SkillGraph());
            _selectedExcelSkillId = null;
            _skillDesc = string.Empty;
            _graphView?.ApplyValidationResult(new ValidationResult());
            Log("[NEW] 已清空编辑区");
        }

        private void RunValidate()
        {
            _consoleLines.Clear();
            _consoleEntries.Clear();
            var result = _presenter.Validate();
            _graphView?.ApplyValidationResult(result);
            if (result.Errors.Count > 0)
            {
                Log("[Errors]");
                foreach (var err in result.Errors) LogIssue(err, isError: true);
            }

            if (result.Warnings.Count > 0)
            {
                Log("[Warnings]");
                foreach (var warn in result.Warnings) LogIssue(warn, isError: false);
            }

            if (result.Ok) Log("[OK] Validation passed.");
            RefreshConsole();
        }

        private void RunSimulate()
        {
            _showRunContext = true;
            if (_runContextPanel != null)
            {
                _runContextPanel.style.display = DisplayStyle.Flex;
            }

            _consoleLines.Clear();
            _consoleEntries.Clear();
            var result = _presenter.Validate();
            if (!result.Ok)
            {
                Log("[BLOCKED] 校验失败，无法执行。");
                foreach (var err in result.Errors) LogIssue(err, isError: true);
                RefreshConsole();
                return;
            }

            var ctx = new SkillGraphExecutor.RuntimeContext
            {
                SkillId = _presenter.Graph.SkillId,
                SkillLevel = _runSkillLevel,
                StepIndex = _runStepIndex,
                TickCount = _runTickCount,
                Seed = _runSeed,
                CasterAttrs = ParseJsonDict(_runCasterAttrs),
                TargetAttrs = ParseJsonDict(_runTargetAttrs),
                Config = ParseJsonDict(_runConfig),
            };

            foreach (var line in _presenter.Simulate(ctx))
            {
                Log(line);
            }

            RefreshConsole();
        }

        private void ExportJson()
        {
            var path = EditorUtility.SaveFilePanel("Export Skill JSON", Application.dataPath, "skill_graph.json", "json");
            if (string.IsNullOrEmpty(path)) return;
            _presenter.ExportJson(path, includeLayout: true);
            Log("[Export] 已导出: " + path);
        }

        /// <summary>导出成服务端技能图用例（Lua），放进 combat_mgr/graph_cases/ 用 tools/run_graph_cases.lua 试跑 / 回归。</summary>
        private void ExportCase()
        {
            var skillId = string.IsNullOrEmpty(_presenter.Graph.SkillId) ? "draft" : _presenter.Graph.SkillId;
            var path = EditorUtility.SaveFilePanel(
                "Export Graph Case (Lua)",
                Application.dataPath,
                "case_" + skillId + ".lua",
                "lua");
            if (string.IsNullOrEmpty(path)) return;
            _presenter.ExportCase(path);
            Log("[Export] 已导出技能图用例: " + path);
            Log("[Export] 放到 service/combat_mgr/graph_cases/ 后运行: lua tools/run_graph_cases.lua graph_cases/"
                + Path.GetFileName(path) + " -v");
        }

        private void ImportJson()
        {
            var initial = File.Exists(SkillEditorState.DefaultSkillPath)
                ? SkillEditorState.DefaultSkillPath
                : Application.dataPath;
            var path = EditorUtility.OpenFilePanel("Import Skill JSON", initial, "json");
            if (string.IsNullOrEmpty(path)) return;
            _frameAllAfterGraphSync = true;
            _presenter.ImportJson(path);
            Log("[Import] 已导入: " + path);
        }

        private void QuickSave()
        {
            _presenter.QuickSave(SkillEditorState.DefaultSkillPath);
            Log("[SAVE] 已保存默认文件: " + SkillEditorState.DefaultSkillPath);
        }

        private void RefreshCatalog()
        {
            try
            {
                _presenter.LoadCatalog(CatalogAssetPath);
                _palette?.Rebuild();
                OnPresenterGraphLoaded();
                Log(_presenter.Contract != null
                    ? $"[REFRESH] 已刷新 action_catalog + 服务端节点契约（{_presenter.Contract.Nodes.Count} 个节点）"
                    : "[REFRESH] 已刷新 action_catalog；没找到 Config/" + SkillGraphPresenter.ContractFileName
                      + "，端口校验不可用");
            }
            catch (Exception ex)
            {
                Log("[REFRESH] 失败: " + ex.Message);
            }
        }

        private void TryLoadDefaultJson()
        {
            var path = SkillEditorState.DefaultSkillPath;
            if (!File.Exists(path)) return;
            try
            {
                _frameAllAfterGraphSync = true;
                _presenter.ImportJson(path);
                Log("[LOAD] 已自动加载默认文件: " + path);
            }
            catch (Exception ex)
            {
                Log("[LOAD] 默认文件加载失败: " + ex.Message);
            }
        }

        private void SelectExcel()
        {
            var path = EditorUtility.OpenFilePanel("选择 Excel", GetDefaultExcelFolder(), "xlsx");
            if (string.IsNullOrEmpty(path)) return;
            _excelPath = path;
            LoadExcel(path);
            SaveEditorState();
        }

        private void LoadExcel(string path, string preferredSkillId = null)
        {
            try
            {
                var rows = _presenter.LoadExcelSkills(path);
                _excelSkills = rows.ToDictionary(r => r.Id, r => r);
                Log("[EXCEL] 已加载 " + rows.Count + " 条技能: " + path);
                RefreshSkillPopup();

                var skillToLoad = ResolveSkillIdToLoad(preferredSkillId);
                if (!string.IsNullOrEmpty(skillToLoad))
                {
                    LoadSkillFromExcel(skillToLoad, frameAll: true);
                }
            }
            catch (Exception ex)
            {
                Log("[EXCEL] 打开失败: " + ex.Message);
            }
        }

        private string ResolveSkillIdToLoad(string preferredSkillId)
        {
            if (!string.IsNullOrWhiteSpace(preferredSkillId)
                && _excelSkills.ContainsKey(preferredSkillId.Trim()))
            {
                return preferredSkillId.Trim();
            }

            if (!string.IsNullOrEmpty(_skillSearch) && _excelSkills.ContainsKey(_skillSearch))
            {
                return _skillSearch;
            }

            if (_excelSkills.Count > 0)
            {
                return _excelSkills.Keys.OrderBy(k => k).First();
            }

            return null;
        }

        private void LoadSkillFromExcel(string skillId, bool frameAll = false)
        {
            if (string.IsNullOrWhiteSpace(skillId) || skillId == "(无)")
            {
                return;
            }

            skillId = skillId.Trim();
            if (TryLoadSkillFromCache(skillId, frameAll))
            {
                return;
            }

            if (string.IsNullOrEmpty(_excelPath))
            {
                Log("[EXCEL] 未找到技能 " + skillId);
                return;
            }

            try
            {
                var graph = _presenter.ReadSkillGraphFromExcel(_excelPath, skillId);
                var desc = _excelSkills.TryGetValue(skillId, out var row)
                    ? row.Desc ?? string.Empty
                    : string.Empty;
                ApplyLoadedSkill(graph, skillId, desc, saveState: false, frameAll: false, source: "disk");
            }
            catch (Exception ex)
            {
                Log("[EXCEL] 加载失败: " + ex.Message);
            }
        }

        private bool TryLoadSkillFromCache(string skillId, bool frameAll = false)
        {
            if (!_excelSkills.TryGetValue(skillId, out var cached)
                || cached.Payload?.Nodes == null
                || cached.Payload.Nodes.Count == 0)
            {
                return false;
            }

            ApplyLoadedSkill(
                SkillSerializer.DtoToGraph(cached.Payload),
                skillId,
                cached.Desc ?? string.Empty,
                saveState: false,
                frameAll: frameAll,
                source: "cache");
            return true;
        }

        private void ApplyLoadedSkill(
            SkillGraph graph,
            string skillId,
            string desc,
            bool saveState,
            bool frameAll,
            string source)
        {
            _selectedExcelSkillId = skillId;
            _skillSearch = skillId;
            _skillDesc = desc ?? string.Empty;
            graph.SkillId = skillId;
            _frameAllAfterGraphSync = frameAll;
            _presenter.SetGraph(graph);
            RefreshSkillPopup();
            Log("[EXCEL] 已加载技能 " + skillId + " (" + source + ")");
            if (saveState)
            {
                SaveEditorState();
            }
        }

        private void SaveSkillToExcel()
        {
            if (string.IsNullOrEmpty(_excelPath))
            {
                EditorUtility.DisplayDialog("保存技能", "请先选择 Excel 文件", "OK");
                return;
            }

            var skillId = _presenter.Graph.SkillId?.Trim();
            if (string.IsNullOrWhiteSpace(skillId))
            {
                EditorUtility.DisplayDialog("保存技能", "技能 id 不能为空（请在右侧「技能基础信息」填写）", "OK");
                return;
            }

            var desc = _skillDesc?.Trim();
            if (string.IsNullOrWhiteSpace(desc))
            {
                EditorUtility.DisplayDialog("保存技能", "技能描述不能为空（请在右侧「技能基础信息」填写）", "OK");
                return;
            }

            try
            {
                var row = _presenter.SaveSkillToExcel(_excelPath, skillId, desc);
                _selectedExcelSkillId = skillId;
                _skillDesc = desc;
                _excelSkills[skillId] = new ExcelSkillRow
                {
                    Id = skillId,
                    Desc = desc,
                    Payload = SkillSerializer.GraphToDto(_presenter.Graph),
                    SheetRow = row,
                };
                RefreshSkillPopup();
                Log("[EXCEL] 已保存技能 " + skillId + " (row=" + row + ")");
                EditorUtility.DisplayDialog("保存技能", "已保存技能 " + skillId, "OK");
            }
            catch (Exception ex)
            {
                EditorUtility.DisplayDialog("保存技能", ex.Message, "OK");
            }
        }

        private void SelectSkillBySearch()
        {
            var ids = _excelSkills.Keys.OrderBy(id => id).ToList();
            var idx = ids.FindIndex(id => id == _skillSearch);
            if (idx < 0) idx = ids.FindIndex(id => id.StartsWith(_skillSearch, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = ids.FindIndex(id => id.IndexOf(_skillSearch, StringComparison.OrdinalIgnoreCase) >= 0);
            if (idx >= 0) LoadSkillFromExcel(ids[idx]);
            else if (_excelSkills.ContainsKey(_skillSearch)) LoadSkillFromExcel(_skillSearch);
        }

        private void SaveEditorState()
        {
            if (_restoringState) return;
            SkillEditorState.Save(new SkillEditorStateData
            {
                ExcelPathCurrent = _excelPath,
                SkillSearchText = _skillSearch,
                SkillSelected = _selectedExcelSkillId ?? string.Empty,
            });
        }

        private void RestoreEditorState()
        {
            _restoringState = true;
            var state = SkillEditorState.Load();
            _excelPath = state.ExcelPathCurrent ?? string.Empty;
            _skillSearch = string.IsNullOrEmpty(state.SkillSearchText) ? "30001" : state.SkillSearchText;
            _restoringState = false;

            if (!string.IsNullOrEmpty(_excelPath) && File.Exists(_excelPath))
            {
                LoadExcel(_excelPath, state.SkillSelected);
            }
        }

        private static string GetDefaultExcelFolder()
        {
            var configExcel = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Config/Excel"));
            return Directory.Exists(configExcel) ? configExcel : Application.dataPath;
        }

        private void Log(string line)
        {
            _consoleLines.Add(line);
            _consoleEntries.Add(new ConsoleEntry { Text = line });
            RefreshConsole();
        }

        private void LogIssue(string message, bool isError)
        {
            var line = "- " + message;
            _consoleLines.Add(line);
            _consoleEntries.Add(new ConsoleEntry
            {
                Text = line,
                NodeId = SkillValidationParser.TryExtractNodeId(message),
                IsError = isError,
            });
            RefreshConsole();
        }

        private void RefreshConsole()
        {
            if (_consoleScroll == null)
            {
                return;
            }

            _consoleScroll.Clear();

            _consoleTextField = new TextField
            {
                value = BuildConsoleText(),
            };
            StyleConsoleTextField(_consoleTextField, multiline: true);
            var lineCount = Math.Max(3, BuildConsoleText().Split('\n').Length);
            _consoleTextField.style.minHeight = lineCount * 17;
            _consoleTextField.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction("Copy", _ =>
                {
                    if (HasTextFieldSelection(_consoleTextField))
                    {
                        EditorGUIUtility.systemCopyBuffer = GetConsoleSelectedText();
                    }
                    else
                    {
                        CopyConsoleToClipboard();
                    }
                });
                evt.menu.AppendAction("Copy All", _ => CopyConsoleToClipboard());
                evt.menu.AppendAction("Select All", _ => SelectAllConsoleText());
                evt.menu.AppendAction("Focus Node", _ => FocusNodeFromConsoleSelection());
            }));

            _consoleScroll.Add(_consoleTextField);
        }

        private sealed class ConsoleEntry
        {
            public string Text;
            public string NodeId;
            public bool IsError;
        }

        private static Dictionary<string, object> ParseJsonDict(string json)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, object>();
                return Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(json)
                       ?? new Dictionary<string, object>();
            }
            catch
            {
                return new Dictionary<string, object>();
            }
        }
    }
}
