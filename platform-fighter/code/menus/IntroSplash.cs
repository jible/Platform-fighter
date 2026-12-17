using Godot;

// Plays the Jible intro animation on startup, then moves to the title screen.
// Any key / button / click skips it.
public partial class IntroSplash : Control
{
    private const string TitleScenePath = "res://code/menus/TitleScreen.tscn";

    // How much of the screen height the 100x100 frame should fill.
    [Export] public float ScreenHeightFraction = 0.6f;
    // Seconds to fade to black after the animation ends.
    [Export] public float FadeOutTime = 0.4f;
    // The frame the hand hits the jar (the yellow flash), counted from 0. The slap sound plays as it appears
    [Export] public int SlapFrame = 4;
    // The frame the name appears on the jar. The voice saying it plays as it appears
    [Export] public int VoiceFrame = 8;

    private AnimatedSprite2D _sprite;
    private AudioStreamPlayer _slapSound;
    private AudioStreamPlayer _voiceSound;
    private bool _leaving;

    public override void _Ready()
    {
        _sprite = GetNode<AnimatedSprite2D>("Intro");
        GetViewport().SizeChanged += CenterSprite;
        CenterSprite();

        _slapSound = GetNode<AudioStreamPlayer>("SlapSound");
        _voiceSound = GetNode<AudioStreamPlayer>("VoiceSound");
        _sprite.FrameChanged += OnFrameChanged;
        _sprite.AnimationFinished += Leave;
        _sprite.Play("intro");
    }

    public override void _ExitTree()
    {
        GetViewport().SizeChanged -= CenterSprite;
    }

    public override void _Input(InputEvent @event)
    {
        bool pressed = @event is InputEventKey or InputEventMouseButton or InputEventJoypadButton;
        if (pressed && @event.IsPressed() && !@event.IsEcho())
            Leave();
    }

    private void OnFrameChanged()
    {
        if (_leaving) return;
        if (_sprite.Frame == SlapFrame) _slapSound.Play();
        if (_sprite.Frame == VoiceFrame) _voiceSound.Play();
    }

    private void CenterSprite()
    {
        Vector2 size = GetViewportRect().Size;
        // Integer scale keeps pixel art crisp.
        float scale = Mathf.Max(1f, Mathf.Floor(size.Y * ScreenHeightFraction / 100f));
        _sprite.Scale = new Vector2(scale, scale);
        _sprite.Position = size / 2f;
    }

    private void Leave()
    {
        if (_leaving) return;
        _leaving = true;

        Tween tween = CreateTween();
        tween.TweenProperty(_sprite, "modulate:a", 0f, FadeOutTime);
        tween.TweenCallback(Callable.From(() => GetTree().ChangeSceneToFile(TitleScenePath)));
    }
}
