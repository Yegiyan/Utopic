using System;

namespace Utopic;

internal sealed class IslandShapeOptions
{
    private readonly record struct Slider(string Label, int Min, int Max);

    private const int Default = 100;
    private const int Step = 5;
    public const float DefaultPosition = 0.5f;
    private static readonly Slider[] Sliders =
    [
        new("ISLAND SIZE", 60, 140),
        new("LAND WIDTH", 70, 140),
        new("COAST ROUGHNESS", 0, 140),
        new("COASTAL LOBES", 0, 200)
    ];
    private readonly int[] values = Array.ConvertAll(Sliders, _ => Default);

    public static int Count => Sliders.Length;
    public static string Label(int index) => Sliders[index].Label;
    public float Size => values[0] / 100f;
    public float LandWidth => values[1] / 100f;
    public float CoastRoughness => values[2] / 100f;
    public float CoastalLobes => values[3] / 100f;

    public string DisplayValue(int index) => $"{values[index]}%";
    public float Position(int index)
    {
        int offset = values[index] - Default;
        return DefaultPosition + offset / (2f * HalfRange(Sliders[index], offset < 0));
    }

    // Each half of the track uses its own range so 100% stays centered.
    private static int HalfRange(Slider slider, bool belowDefault) =>
        belowDefault ? Default - slider.Min : slider.Max - Default;

    public bool CanDecrease(int index) => values[index] > Sliders[index].Min;
    public bool CanIncrease(int index) => values[index] < Sliders[index].Max;

    public void SetPosition(int index, float position)
    {
        float offset = 2 * Math.Clamp(position, 0f, 1f) - 1;
        float steps = offset * HalfRange(Sliders[index], offset < 0) / Step;
        values[index] = Default + (int)MathF.Round(steps) * Step;
    }

    public void Adjust(int index, int direction) =>
        values[index] = Math.Clamp(values[index] + direction * Step, Sliders[index].Min, Sliders[index].Max);
}
