using FS1.Core.Base;

namespace FS1.Models.Application
{
    public interface IReadOnlyInteractionState
    {
        IReadOnlyReactiveProperty<bool> IsDraggingFacility { get; }
        IReadOnlyReactiveProperty<bool> IsCameraMovedSincePress { get; }
        IReadOnlyReactiveProperty<int> EditButtonPressedFrame { get; }
        IReadOnlyReactiveProperty<bool> IsDragBlockedByButton { get; }
        IReadOnlyReactiveProperty<bool> IsPointerDownOnBuildCatalog { get; }
    }

    public interface IInteractionState : IReadOnlyInteractionState
    {
        void SetDraggingFacility(bool value);
        void SetCameraMovedSincePress(bool value);
        void SetEditButtonPressedFrame(int frame);
        void SetDragBlockedByButton(bool value);
        void SetPointerDownOnBuildCatalog(bool value);
    }

    public sealed class InteractionState : IInteractionState
    {
        private readonly ReactiveProperty<bool> isDraggingFacility = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> isCameraMovedSincePress = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<int> editButtonPressedFrame = new ReactiveProperty<int>(-1);
        private readonly ReactiveProperty<bool> isDragBlockedByButton = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> isPointerDownOnBuildCatalog = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<bool> IsDraggingFacility => isDraggingFacility;
        public IReadOnlyReactiveProperty<bool> IsCameraMovedSincePress => isCameraMovedSincePress;
        public IReadOnlyReactiveProperty<int> EditButtonPressedFrame => editButtonPressedFrame;
        public IReadOnlyReactiveProperty<bool> IsDragBlockedByButton => isDragBlockedByButton;
        public IReadOnlyReactiveProperty<bool> IsPointerDownOnBuildCatalog => isPointerDownOnBuildCatalog;

        public void SetDraggingFacility(bool value) => isDraggingFacility.Value = value;
        public void SetCameraMovedSincePress(bool value) => isCameraMovedSincePress.Value = value;
        public void SetEditButtonPressedFrame(int frame) => editButtonPressedFrame.Value = frame;
        public void SetDragBlockedByButton(bool value) => isDragBlockedByButton.Value = value;
        public void SetPointerDownOnBuildCatalog(bool value) => isPointerDownOnBuildCatalog.Value = value;
    }
}
