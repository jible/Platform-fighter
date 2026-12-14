using Godot;

// Moves the stage editor's camera around a pivot, like Godot's own 3D view: drag with the middle or right button to orbit,
// hold shift while dragging to pan, and scroll to zoom. It starts where the scene placed the camera
public partial class StageEditorCamera : Node
{
    // Each wheel notch scales the distance to the pivot by this, matching the hitbox editor
    private const float ZoomStep = 1.15f;
    private const float MinDistance = 1f;
    private const float MaxDistance = 200f;
    private const float OrbitSpeed = 0.005f; // Radians per pixel
    // Just short of straight up and down, where the view would flip
    private static readonly float MaxPitch = Mathf.DegToRad(89f);

    // Set before this is added to the tree
    public Camera3D Camera;

    private Transform3D startTransform;
    private Vector3 pivot;
    private float yaw, pitch, distance;
    // The button that started the drag, or None
    private MouseButton dragButton = MouseButton.None;

    public override void _Ready()
    {
        startTransform = Camera.Transform;
        ResetView();
    }

    // Back to where the scene placed the camera
    public void ResetView()
    {
        Camera.Transform = startTransform;
        Vector3 rotation = startTransform.Basis.GetEuler();
        pitch = rotation.X;
        yaw = rotation.Y;
        // The pivot is the point at the middle of the view on z = 0, the plane the stage's collision is on
        distance = startTransform.Origin.Z / startTransform.Basis.Z.Z;
        pivot = startTransform.Origin - startTransform.Basis.Z * distance;
    }

    // Only a drag that's already going. Read before the panel gets it, so dragging across the panel doesn't stop it
    public override void _Input(InputEvent input)
    {
        if (dragButton == MouseButton.None) return;
        if (input is InputEventMouseButton { Pressed: false } button && button.ButtonIndex == dragButton)
        {
            dragButton = MouseButton.None;
            GetViewport().SetInputAsHandled();
        }
        else if (input is InputEventMouseMotion motion)
        {
            // The release was missed, such as when the window lost focus
            if (motion.ButtonMask == 0)
            {
                dragButton = MouseButton.None;
                return;
            }
            if (motion.ShiftPressed) Pan(motion.Relative);
            else Orbit(motion.Relative);
            GetViewport().SetInputAsHandled();
        }
    }

    // Whatever the panel didn't use
    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Middle or MouseButton.Right } button)
        {
            if (dragButton == MouseButton.None) dragButton = button.ButtonIndex;
            GetViewport().SetInputAsHandled();
            return;
        }

        float scale = input switch
        {
            InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp } => 1f / ZoomStep,
            InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown } => ZoomStep,
            // Scrolling down, which is a positive delta, zooms out like the wheel
            InputEventPanGesture pan => Mathf.Pow(ZoomStep, pan.Delta.Y),
            // Spreading the fingers is a factor above 1, which zooms in
            InputEventMagnifyGesture magnify when magnify.Factor > 0f => 1f / magnify.Factor,
            _ => 1f,
        };
        if (scale == 1f) return;
        distance = Mathf.Clamp(distance * scale, MinDistance, MaxDistance);
        Apply();
        GetViewport().SetInputAsHandled();
    }

    private void Orbit(Vector2 pixels)
    {
        yaw -= pixels.X * OrbitSpeed;
        pitch = Mathf.Clamp(pitch - pixels.Y * OrbitSpeed, -MaxPitch, MaxPitch);
        Apply();
    }

    // Scaled so the pivot's depth follows the mouse exactly, at any zoom
    private void Pan(Vector2 pixels)
    {
        float viewHeight = 2f * distance * Mathf.Tan(Mathf.DegToRad(Camera.Fov) / 2f);
        float unitsPerPixel = viewHeight / GetViewport().GetVisibleRect().Size.Y;
        Basis basis = Camera.Transform.Basis;
        pivot += (basis.Y * pixels.Y - basis.X * pixels.X) * unitsPerPixel;
        Apply();
    }

    private void Apply()
    {
        Basis basis = Basis.FromEuler(new Vector3(pitch, yaw, 0f));
        Camera.Transform = new Transform3D(basis, pivot + basis.Z * distance);
    }
}
