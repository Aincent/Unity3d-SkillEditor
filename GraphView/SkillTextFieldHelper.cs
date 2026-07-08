using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    internal static class SkillTextFieldHelper
    {
        public static void ApplyPlaceholder(TextField field, string placeholder)
        {
            if (field == null || string.IsNullOrEmpty(placeholder))
            {
                return;
            }

            field.tooltip = placeholder;

            var editionProp = field.GetType().GetProperty("textEdition");
            var textEdition = editionProp?.GetValue(field) as TextElement;
            if (textEdition == null)
            {
                return;
            }

            var placeholderProp = textEdition.GetType().GetProperty("placeholder");
            if (placeholderProp != null && placeholderProp.CanWrite)
            {
                placeholderProp.SetValue(textEdition, placeholder);
            }
        }
    }
}
