using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkillEditor.Data;
using SkillEditor.Excel;

namespace SkillEditor.GraphView
{
    public sealed class SkillGraphPresenter
    {
        public SkillGraph Graph { get; private set; } = new SkillGraph();
        public Dictionary<int, ActionDefinition> Catalog { get; private set; } = new Dictionary<int, ActionDefinition>();
        public ActionCatalogSchema Schema { get; private set; } = new ActionCatalogSchema();

        /// <summary>服务端节点契约（Config/skill_graph_nodes.json）；文件不存在时为 null。</summary>
        public NodeContract Contract { get; private set; }

        public const string ContractFileName = "skill_graph_nodes.json";

        private readonly ExcelSkillRepository _excelRepo = new ExcelSkillRepository();
        private bool _suspendUndoRecording;

        internal SkillGraphUndoHistory UndoHistory { get; } = new SkillGraphUndoHistory();

        public event Action GraphLoaded;
        public event Action GraphSaved;

        public void LoadCatalog(string assetPath)
        {
            var fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("缺少 action_catalog", fullPath);
            }

            var bundle = ActionCatalogLoader.LoadBundleFromFile(fullPath);
            var contractPath = Path.Combine(Path.GetDirectoryName(fullPath) ?? string.Empty, ContractFileName);
            Contract = File.Exists(contractPath) ? NodeContract.LoadFromFile(contractPath) : null;
            ActionCatalogLoader.ApplyContract(bundle, Contract);
            Catalog = bundle.ByType;
            Schema = bundle.Schema ?? new ActionCatalogSchema();
        }

        public void SetGraph(SkillGraph graph)
        {
            Graph = graph ?? new SkillGraph();
            SkillGraphMigrator.MigrateGraph(Graph, Catalog);
            ClearUndoHistory();
            GraphLoaded?.Invoke();
        }

        public void RecordUndoSnapshot()
        {
            if (_suspendUndoRecording)
            {
                return;
            }

            UndoHistory.Push(Graph);
        }

        public void ClearUndoHistory()
        {
            UndoHistory.Clear();
        }

        public bool TryUndo()
        {
            var restored = UndoHistory.Undo(Graph);
            if (restored == null)
            {
                return false;
            }

            RestoreGraph(restored);
            return true;
        }

        public bool TryRedo()
        {
            var restored = UndoHistory.Redo(Graph);
            if (restored == null)
            {
                return false;
            }

            RestoreGraph(restored);
            return true;
        }

        private void RestoreGraph(SkillGraph graph)
        {
            _suspendUndoRecording = true;
            try
            {
                Graph = graph ?? new SkillGraph();
                SkillGraphMigrator.MigrateGraph(Graph, Catalog);
                GraphLoaded?.Invoke();
            }
            finally
            {
                _suspendUndoRecording = false;
            }
        }

        public SkillNode AddNode(int actionType, float x, float y)
        {
            Catalog.TryGetValue(actionType, out var def);
            var node = new SkillNode
            {
                ActionType = actionType,
                X = x,
                Y = y,
                Params = ActionCatalogLoader.CreateDefaultParams(def, Schema),
            };
            Graph.AddNode(node);
            return node;
        }

        public IReadOnlyList<ExcelSkillRow> LoadExcelSkills(string excelPath)
        {
            return _excelRepo.LoadAll(excelPath);
        }

        public SkillGraph ReadSkillGraphFromExcel(string excelPath, string skillId)
        {
            return _excelRepo.LoadSkillGraph(excelPath, skillId);
        }

        public void LoadSkillFromExcel(string excelPath, string skillId)
        {
            var graph = ReadSkillGraphFromExcel(excelPath, skillId);
            SetGraph(graph);
        }

        public int SaveSkillToExcel(string excelPath, string skillId, string desc)
        {
            SkillGraphMigrator.DeduplicateDataLinks(Graph, Catalog);
            var row = _excelRepo.SaveSkill(excelPath, skillId, desc, Graph);
            Graph.SkillId = skillId;
            GraphSaved?.Invoke();
            return row;
        }

        public void ImportJson(string path)
        {
            SetGraph(SkillSerializer.ImportGraphJsonFile(path));
        }

        public void ExportJson(string path, bool includeLayout = true)
        {
            SkillGraphMigrator.DeduplicateDataLinks(Graph, Catalog);
            SkillSerializer.ExportGraphJson(Graph, path, pretty: true, includeLayout: includeLayout);
        }

        public void ExportCase(string path)
        {
            SkillGraphMigrator.DeduplicateDataLinks(Graph, Catalog);
            File.WriteAllText(path, SkillCaseExporter.ToLuaCase(Graph));
        }

        public void QuickSave(string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            ExportJson(path, includeLayout: true);
        }

        public ValidationResult Validate()
        {
            return SkillValidator.ValidateGraph(Graph, Catalog, Schema, Contract);
        }

        public List<string> Simulate(SkillGraphExecutor.RuntimeContext context)
        {
            return SkillGraphExecutor.Simulate(Graph, Catalog, context);
        }

        public IEnumerable<(string path, List<ActionDefinition> actions)> BuildPaletteGroups()
        {
            return Catalog.Values
                .GroupBy(def =>
                {
                    if (def.CategoryPath != null && def.CategoryPath.Count > 0)
                    {
                        return string.Join("/", def.CategoryPath);
                    }

                    return def.Category ?? "Action";
                })
                .OrderBy(g => g.Key)
                .Select(g => (g.Key, g.OrderBy(d => d.ActionType).ToList()));
        }
    }
}
