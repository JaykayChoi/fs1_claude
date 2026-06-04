using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Core.UI
{
    /// <summary>
    /// Label with 8-direction stroke outline (8방향) + fill on top. Replicates
    /// CSS <c>-webkit-text-stroke</c> + <c>paint-order: stroke fill</c>
    /// which Unity UI Toolkit does not support natively.
    ///
    /// Internal structure: 1 sizer (hidden, drives layout) + 8 stroke
    /// labels (dark, offset N/S/E/W/NE/NW/SE/SW) + 1 fill label (white,
    /// on top). Font styling (size, definition, letter-spacing) is
    /// inherited from the StrokeFillLabel element via USS cascade.
    ///
    /// USS classes for styling internals:
    ///   .stroke-fill-label__stroke  — stroke color
    ///   .stroke-fill-label__fill    — fill color + text-shadow
    /// </summary>
    [UxmlElement]
    public partial class StrokeFillLabel : VisualElement
    {
        private static readonly Vector2[] StrokeDirections =
        {
            new(0, -1), new(0, 1), new(1, 0), new(-1, 0),
            new(0.707f, -0.707f), new(-0.707f, -0.707f),
            new(0.707f, 0.707f), new(-0.707f, 0.707f)
        };

        public const string UssClassName = "stroke-fill-label";
        public const string StrokeUssClassName = "stroke-fill-label__stroke";
        public const string FillUssClassName = "stroke-fill-label__fill";
        public const string SizerUssClassName = "stroke-fill-label__sizer";

        private readonly Label sizerLabel;
        private readonly Label[] strokeLabels = new Label[8];
        private readonly Label fillLabel;

        private string currentText = "";
        private float currentStrokeOffset = 3f;

        [UxmlAttribute]
        public string text
        {
            get => currentText;
            set
            {
                currentText = value ?? "";
                SyncText();
            }
        }

        [UxmlAttribute("stroke-offset")]
        public float strokeOffset
        {
            get => currentStrokeOffset;
            set
            {
                currentStrokeOffset = value;
                UpdateStrokePositions();
            }
        }

        public StrokeFillLabel()
        {
            AddToClassList(UssClassName);
            pickingMode = PickingMode.Ignore;

            sizerLabel = new Label();
            sizerLabel.AddToClassList(SizerUssClassName);
            sizerLabel.pickingMode = PickingMode.Ignore;
            sizerLabel.style.visibility = Visibility.Hidden;
            Add(sizerLabel);

            for (int i = 0; i < 8; i++)
            {
                var stroke = new Label();
                stroke.AddToClassList(StrokeUssClassName);
                stroke.pickingMode = PickingMode.Ignore;
                stroke.style.position = Position.Absolute;
                stroke.style.left = 0;
                stroke.style.top = 0;
                Add(stroke);
                strokeLabels[i] = stroke;
            }

            fillLabel = new Label();
            fillLabel.AddToClassList(FillUssClassName);
            fillLabel.pickingMode = PickingMode.Ignore;
            fillLabel.style.position = Position.Absolute;
            fillLabel.style.left = 0;
            fillLabel.style.top = 0;
            Add(fillLabel);

            UpdateStrokePositions();
        }

        private void SyncText()
        {
            sizerLabel.text = currentText;
            fillLabel.text = currentText;
            foreach (Label stroke in strokeLabels)
            {
                stroke.text = currentText;
            }
        }

        private void UpdateStrokePositions()
        {
            for (int i = 0; i < strokeLabels.Length; i++)
            {
                if (strokeLabels[i] == null)
                {
                    return;
                }

                float x = StrokeDirections[i].x * currentStrokeOffset;
                float y = StrokeDirections[i].y * currentStrokeOffset;
                strokeLabels[i].style.translate = new Translate(x, y);
            }
        }
    }
}
