using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OfficeOpenXml;
using SkillEditor.Data;

namespace SkillEditor.Excel
{
    public sealed class ExcelSkillRepository
    {
        public const string SkillQueueSheetName = "skill_queue";
        public const int DataStartRow = 5;
        public const int HeaderScanMaxRow = 20;

        private static readonly string[] RequiredHeaders = { "id", "desc", "nodes", "exec", "data" };

        public IReadOnlyList<ExcelSkillRow> LoadAll(string excelPath)
        {
            if (!File.Exists(excelPath))
            {
                throw new FileNotFoundException("Excel 文件不存在", excelPath);
            }

            using (var package = new ExcelPackage(new FileInfo(excelPath)))
            {
                var ws = package.Workbook.Worksheets[SkillQueueSheetName];
                if (ws == null)
                {
                    throw new InvalidOperationException("Excel 缺少 skill_queue 页签");
                }

                var header = FindSkillQueueHeader(ws);
                if (header == null)
                {
                    throw new InvalidOperationException("未找到 id/desc/nodes/exec/data 表头");
                }

                var rows = new List<ExcelSkillRow>();
                var maxRow = ws.Dimension?.End.Row ?? 0;
                for (var row = DataStartRow; row <= maxRow; row++)
                {
                    var id = GetCellText(ws, row, header.IdCol1Based).Trim();
                    if (string.IsNullOrEmpty(id))
                    {
                        continue;
                    }

                    var payload = SkillSerializer.ParsePayloadFromExcelCells(
                        GetCellText(ws, row, header.NodesCol1Based),
                        GetCellText(ws, row, header.ExecCol1Based),
                        GetCellText(ws, row, header.DataCol1Based));

                    rows.Add(new ExcelSkillRow
                    {
                        Id = id,
                        Desc = GetCellText(ws, row, header.DescCol1Based),
                        Payload = payload,
                        SheetRow = row,
                    });
                }

                return rows;
            }
        }

        public SkillGraph LoadSkillGraph(string excelPath, string skillId)
        {
            var row = LoadAll(excelPath).FirstOrDefault(r => r.Id == skillId.Trim());
            if (row == null)
            {
                throw new KeyNotFoundException("未找到技能: " + skillId);
            }

            if (row.Payload.Nodes == null || row.Payload.Nodes.Count == 0)
            {
                throw new InvalidOperationException("技能 " + skillId + " 的 nodes 为空");
            }

            var graph = SkillSerializer.DtoToGraph(row.Payload);
            graph.SkillId = row.Id;
            return graph;
        }

        public int SaveSkill(string excelPath, string skillId, string desc, SkillGraph graph)
        {
            if (string.IsNullOrWhiteSpace(excelPath))
            {
                throw new ArgumentException("Excel 路径不能为空", nameof(excelPath));
            }

            if (string.IsNullOrWhiteSpace(skillId))
            {
                throw new ArgumentException("技能 id 不能为空", nameof(skillId));
            }

            if (string.IsNullOrWhiteSpace(desc))
            {
                throw new ArgumentException("技能描述不能为空", nameof(desc));
            }

            var payload = SkillSerializer.GraphToDto(graph, includeLayout: false);
            if (payload.Nodes == null || payload.Nodes.Count == 0)
            {
                throw new InvalidOperationException("nodes 不能为空");
            }

            if (!File.Exists(excelPath))
            {
                throw new FileNotFoundException("Excel 文件不存在", excelPath);
            }

            var fileInfo = new FileInfo(excelPath);
            using (var package = new ExcelPackage(fileInfo))
            {
                var ws = package.Workbook.Worksheets[SkillQueueSheetName];
                if (ws == null)
                {
                    throw new InvalidOperationException("Excel 缺少 skill_queue 页签");
                }

                var header = FindSkillQueueHeader(ws);
                if (header == null)
                {
                    throw new InvalidOperationException("未找到 id/desc/nodes/exec/data 表头");
                }

                var targetRow = FindUpsertRow(ws, header, skillId.Trim());
                ws.Cells[targetRow, header.IdCol1Based].Value = skillId.Trim();
                ws.Cells[targetRow, header.DescCol1Based].Value = desc;
                ws.Cells[targetRow, header.NodesCol1Based].Value = SkillSerializer.ToCompactJson(payload.Nodes);
                ws.Cells[targetRow, header.ExecCol1Based].Value = SkillSerializer.ToCompactJson(payload.Exec ?? new List<ExecEdgeDto>());
                ws.Cells[targetRow, header.DataCol1Based].Value = SkillSerializer.ToCompactJson(payload.Data ?? new List<DataEdgeDto>());
                package.Save();
                return targetRow;
            }
        }

        public static SkillQueueHeaderMap FindSkillQueueHeader(ExcelWorksheet ws)
        {
            var maxScan = Math.Min(HeaderScanMaxRow, ws.Dimension?.End.Row ?? 0);
            var maxCol = ws.Dimension?.End.Column ?? 0;
            for (var row = 1; row <= maxScan; row++)
            {
                var values = new List<string>();
                for (var col = 1; col <= maxCol; col++)
                {
                    values.Add((GetCellText(ws, row, col) ?? string.Empty).Trim().ToLowerInvariant());
                }

                if (!RequiredHeaders.All(values.Contains))
                {
                    continue;
                }

                return new SkillQueueHeaderMap
                {
                    HeaderRow = row,
                    IdCol = values.IndexOf("id"),
                    DescCol = values.IndexOf("desc"),
                    NodesCol = values.IndexOf("nodes"),
                    ExecCol = values.IndexOf("exec"),
                    DataCol = values.IndexOf("data"),
                };
            }

            return null;
        }

        private static int FindUpsertRow(ExcelWorksheet ws, SkillQueueHeaderMap header, string skillId)
        {
            var maxRow = ws.Dimension?.End.Row ?? DataStartRow;
            int? targetRow = null;
            int? firstEmptyRow = null;
            for (var row = DataStartRow; row <= maxRow; row++)
            {
                var cellText = GetCellText(ws, row, header.IdCol1Based).Trim();
                if (cellText == skillId)
                {
                    targetRow = row;
                    break;
                }

                if (!firstEmptyRow.HasValue && string.IsNullOrEmpty(cellText))
                {
                    firstEmptyRow = row;
                }
            }

            if (targetRow.HasValue)
            {
                return targetRow.Value;
            }

            return firstEmptyRow ?? (maxRow + 1);
        }

        private static string GetCellText(ExcelWorksheet ws, int row, int col)
        {
            var value = ws.Cells[row, col].Value;
            return value == null ? string.Empty : Convert.ToString(value);
        }
    }
}
