using System.Collections.Generic;
using SkillEditor.Data;

namespace SkillEditor.GraphView
{
    internal sealed class SkillGraphUndoHistory
    {
        private const int MaxDepth = 50;

        private readonly Stack<SkillGraph> _undo = new Stack<SkillGraph>();
        private readonly Stack<SkillGraph> _redo = new Stack<SkillGraph>();

        public bool CanUndo => _undo.Count > 0;

        public bool CanRedo => _redo.Count > 0;

        public void Push(SkillGraph snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            _undo.Push(SkillGraphCloner.Clone(snapshot));
            TrimStack(_undo);
            _redo.Clear();
        }

        public SkillGraph Undo(SkillGraph current)
        {
            if (!CanUndo || current == null)
            {
                return null;
            }

            _redo.Push(SkillGraphCloner.Clone(current));
            TrimStack(_redo);
            return _undo.Pop();
        }

        public SkillGraph Redo(SkillGraph current)
        {
            if (!CanRedo || current == null)
            {
                return null;
            }

            _undo.Push(SkillGraphCloner.Clone(current));
            TrimStack(_undo);
            return _redo.Pop();
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
        }

        private static void TrimStack(Stack<SkillGraph> stack)
        {
            if (stack.Count <= MaxDepth)
            {
                return;
            }

            var items = stack.ToArray();
            stack.Clear();
            for (var i = System.Math.Max(0, items.Length - MaxDepth); i < items.Length; i++)
            {
                stack.Push(items[i]);
            }
        }
    }
}
