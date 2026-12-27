// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Globalization;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ShotNoTrack.Views;

/// <summary>
/// Anti-blind-input-injection challenge: draws numbered targets at fresh
/// random positions and requires clicking 1..N in order. Clicking the wrong
/// target or empty space regenerates every position and restarts from 1.
/// Positions use CSPRNG and are kept only in memory.
/// </summary>
public sealed class RandomPositionChallengeControl : Control
{
    public const int TargetCount = 4;

    private const double VirtualWidth = 320;
    private const double VirtualHeight = 220;
    private const double ChallengeMargin = 38;
    private const double VirtualRadius = 24;
    private const double MinDistance = 66;

    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#1A1A1A"));
    private static readonly IBrush TargetBrush = new SolidColorBrush(Color.Parse("#2D6CDF"));
    private static readonly IBrush CompletedBrush = new SolidColorBrush(Color.Parse("#2E7D32"));
    private static readonly IBrush TextBrush = Brushes.White;
    private static readonly Pen OutlinePen = new(new SolidColorBrush(Color.Parse("#D8E4FF")), 2);

    private readonly List<Target> _targets = new();
    private int _nextNumber = 1;
    private bool _completed;

    public static readonly StyledProperty<int> ChallengeGenerationProperty =
        AvaloniaProperty.Register<RandomPositionChallengeControl, int>(nameof(ChallengeGeneration));

    public static readonly StyledProperty<bool> IsLockedProperty =
        AvaloniaProperty.Register<RandomPositionChallengeControl, bool>(nameof(IsLocked));

    public int ChallengeGeneration
    {
        get => GetValue(ChallengeGenerationProperty);
        set => SetValue(ChallengeGenerationProperty, value);
    }

    public bool IsLocked
    {
        get => GetValue(IsLockedProperty);
        set => SetValue(IsLockedProperty, value);
    }

    public event EventHandler<int>? ProgressChanged;
    public event EventHandler? ChallengeFailed;
    public event EventHandler? ChallengeCompleted;

    public RandomPositionChallengeControl()
    {
        ClipToBounds = true;
        ResetChallenge();
    }

    public void ResetChallenge()
    {
        _nextNumber = 1;
        _completed = false;
        _targets.Clear();

        var points = GeneratePoints();
        var numbers = new[] { 1, 2, 3, 4 };
        for (var i = numbers.Length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (numbers[i], numbers[j]) = (numbers[j], numbers[i]);
        }

        for (var i = 0; i < points.Count; i++)
        {
            _targets.Add(new Target(points[i].X, points[i].Y, numbers[i], Hit: false));
        }

        InvalidateVisual();
        ProgressChanged?.Invoke(this, 0);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ChallengeGenerationProperty)
        {
            ResetChallenge();
        }
        else if (change.Property == IsLockedProperty)
        {
            InvalidateVisual();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IsLocked)
        {
            e.Handled = true;
            return;
        }

        if (_completed || _targets.Count == 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        e.Handled = true;
        _ = ProcessPointerAt(e.GetPosition(this));
    }

    internal bool ProcessPointerAt(Point position)
    {
        if (IsLocked || _completed || _targets.Count == 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return false;
        }

        var scaleX = Bounds.Width / VirtualWidth;
        var scaleY = Bounds.Height / VirtualHeight;
        var hitRadius = GetRenderedRadius() + 8;

        Target? hit = null;
        var bestDistanceSquared = double.MaxValue;
        foreach (var target in _targets)
        {
            var dx = position.X - target.X * scaleX;
            var dy = position.Y - target.Y * scaleY;
            var distanceSquared = dx * dx + dy * dy;
            if (distanceSquared <= hitRadius * hitRadius && distanceSquared < bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                hit = target;
            }
        }

        if (hit is null || hit.Number != _nextNumber)
        {
            ResetChallenge();
            ChallengeFailed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        hit.Hit = true;
        _nextNumber++;
        InvalidateVisual();
        ProgressChanged?.Invoke(this, _nextNumber - 1);

        if (_nextNumber > TargetCount)
        {
            _completed = true;
            ChallengeCompleted?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        context.FillRectangle(BackgroundBrush, bounds);
        if (IsLocked || _targets.Count == 0)
        {
            return;
        }

        var scaleX = bounds.Width / VirtualWidth;
        var scaleY = bounds.Height / VirtualHeight;
        var radius = GetRenderedRadius();
        var fontSize = Math.Max(12, radius * 0.95);

        foreach (var target in _targets)
        {
            var center = new Point(target.X * scaleX, target.Y * scaleY);
            context.DrawEllipse(
                target.Hit ? CompletedBrush : TargetBrush,
                OutlinePen,
                center,
                radius,
                radius);

            var text = new FormattedText(
                target.Number.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold),
                fontSize,
                TextBrush);
            context.DrawText(
                text,
                new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
        }
    }

    private double GetRenderedRadius()
    {
        var scale = Math.Min(Bounds.Width / VirtualWidth, Bounds.Height / VirtualHeight);
        return Math.Clamp(VirtualRadius * scale, 10, 30);
    }

    private static List<(double X, double Y)> GeneratePoints()
    {
        var points = new List<(double X, double Y)>(TargetCount);
        var maxX = (int)(VirtualWidth - ChallengeMargin);
        var maxY = (int)(VirtualHeight - ChallengeMargin);
        for (var attempt = 0; attempt < 2000 && points.Count < TargetCount; attempt++)
        {
            var x = RandomNumberGenerator.GetInt32((int)ChallengeMargin, maxX + 1);
            var y = RandomNumberGenerator.GetInt32((int)ChallengeMargin, maxY + 1);
            var acceptable = true;
            foreach (var point in points)
            {
                var dx = x - point.X;
                var dy = y - point.Y;
                if (dx * dx + dy * dy < MinDistance * MinDistance)
                {
                    acceptable = false;
                    break;
                }
            }

            if (acceptable)
            {
                points.Add((x, y));
            }
        }

        if (points.Count == TargetCount)
        {
            return points;
        }

        // Extremely unlikely fallback with bounded jitter in four quadrants.
        points.Clear();
        for (var quadrant = 0; quadrant < TargetCount; quadrant++)
        {
            var column = quadrant % 2;
            var row = quadrant / 2;
            var centerX = 80 + column * 160;
            var centerY = 55 + row * 115;
            points.Add((
                centerX + RandomNumberGenerator.GetInt32(-20, 21),
                centerY + RandomNumberGenerator.GetInt32(-15, 16)));
        }

        return points;
    }

    private sealed class Target
    {
        public Target(double x, double y, int number, bool Hit)
        {
            X = x;
            Y = y;
            Number = number;
            this.Hit = Hit;
        }

        public double X { get; }
        public double Y { get; }
        public int Number { get; }
        public bool Hit { get; set; }
    }
}
