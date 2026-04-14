using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.MapTimeDisplay;

public class TimePlayedCounter : Component {
    private const float IconTargetWidth = 60f;

    public Vector2 Position;
    public bool CenteredX;
    public bool CanWiggle = true;
    public float Alpha = 1f;
    public float Scale = 1f;
    public float Stroke = 2f;
    public Color Color = Color.White;

    private long timePlayed;
    private Wiggler wiggler;
    private Wiggler iconWiggler;
    private float flashTimer;
    private string sAmount;
    private readonly MTexture icon;
    private readonly float iconScale;
    public long TimePlayed {
        get => timePlayed;
        set {
            if (timePlayed != value) {
                timePlayed = value;
                UpdateString();
                if (CanWiggle) {
                    wiggler.Start();
                    flashTimer = 0.5f;
                }
            }
        }
    }

    public Vector2 RenderPosition => (((Entity != null) ? Entity.Position : Vector2.Zero) + Position).Round();

    public TimePlayedCounter()
        : base(active: true, visible: true) {
        CenteredX = true;
        icon = MTN.Journal["time"];
        iconScale = IconTargetWidth / icon.Width;
        sAmount = Dialog.Time(0L);

        wiggler = Wiggler.Create(0.5f, 3f);
        wiggler.StartZero = true;
        wiggler.UseRawDeltaTime = true;

        iconWiggler = Wiggler.Create(0.5f, 3f);
        iconWiggler.UseRawDeltaTime = true;
        iconWiggler.Start();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void UpdateString() {
        sAmount = Dialog.Time(timePlayed);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Wiggle() {
        wiggler.Start();
        flashTimer = 0.5f;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public override void Update() {
        base.Update();
        if (wiggler.Active) {
            wiggler.Update();
        }
        if (iconWiggler.Active) {
            iconWiggler.Update();
        }
        if (flashTimer > 0f) {
            flashTimer -= Engine.RawDeltaTime;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public override void Render() {
        Vector2 renderPosition = RenderPosition;
        float num = ActiveFont.Measure(sAmount).X;
        float iconWidth = IconTargetWidth;
        float num2 = iconWidth + 8f + num;
        Color color = Color;
        Color black = Color.Black;

        if (flashTimer > 0f && Scene != null && Scene.BetweenRawInterval(0.05f)) {
            color = StrawberriesCounter.FlashColor;
        }
        if (Alpha < 1f) {
            color *= Alpha;
            black *= Alpha;
        }
        if (CenteredX) {
            renderPosition -= Vector2.UnitX * (num2 / 2f) * Scale;
        }

        icon.DrawCentered(
            renderPosition + new Vector2(iconWidth / 2f, 0f) * Scale,
            Color.White * Alpha,
            iconScale * Scale * (1f + iconWiggler.Value * 0.2f)
        );
        ActiveFont.DrawOutline(
            sAmount,
            renderPosition + new Vector2(num2 - num / 2f, -wiggler.Value * 18f) * Scale,
            new Vector2(0.5f, 0.5f),
            Vector2.One * Scale,
            color,
            Stroke,
            black
        );
    }
}
