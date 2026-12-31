using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Windows.Overlay;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class CursorAnimatorTests
{
    private const int StepMs = 8;

    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);

    [Test]
    public void Flight_TakesOnlyALittleLonger_ForAMuchLongerWay()
    {
        var durations = new[] { 20, 200, 1800 }.Select(distance => Fly(100, 100 + distance).Count * StepMs).ToArray();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(durations, Is.Ordered.Ascending);
        Assert.That(durations[0], Is.InRange(120, 180));
        Assert.That(durations[2], Is.InRange(450, 600));
    }

    [Test]
    public void Flight_IsShorter_WhenTheCursorIsFaster()
    {
        var natural = Fly(100, 900).Count;

        Assert.That(Fly(100, 900, speed: 4), Has.Count.EqualTo(natural / 4.0).Within(1.5));
    }

    [Test]
    public void Flight_SpeedsUpAndSlowsDown()
    {
        var flight = Fly(200, 1000);
        var steps = flight.Zip(flight.Skip(1), (a, b) => b.Position.X - a.Position.X).ToArray();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(steps[steps.Length / 2], Is.GreaterThan(steps[0] * 2));
        Assert.That(steps[steps.Length / 2], Is.GreaterThan(steps[^1] * 2));
    }

    [Test]
    public void Flight_TurnsTheBirdWhileItTakesOff()
    {
        var flight = Fly(1000, 300, facing: 1);
        var turned = flight.FindIndex(pose => pose.Facing <= -0.999);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(flight[0].Facing, Is.EqualTo(1));
        Assert.That(turned, Is.InRange(8, flight.Count / 2));
        Assert.That(flight.Take(turned).Any(pose => Math.Abs(pose.Facing) < 0.28), Is.True);
        Assert.That(flight[turned].Position.X, Is.LessThan(999));
    }

    [TestCase(700, 15)]
    [TestCase(100, -15)]
    public void Flight_PointsWhereItGoes_AndLevelsOutBeforeLanding(int targetY, int expected)
    {
        using var animator = Create(new CursorSnapshot(300, 400, 1));
        animator.Enqueue(CreateCue(900, targetY));
        var pitches = StepFlight(animator).ConvertAll(pose => pose.FlightPitch);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(pitches[pitches.Count / 2] / expected, Is.GreaterThan(1));
        Assert.That(pitches[^1], Is.Zero.Within(2));
    }

    [Test]
    public void Flight_EntersFromTheSide_WhenNoPositionIsStored()
    {
        using var animator = Create(null);
        animator.Enqueue(CreateCue(1500, 700));

        Assert.That(StepFlight(animator)[0].Position, Is.EqualTo(new CursorPoint(1180, 700)));
    }

    [TestCase(1, 260)]
    [TestCase(2, 260)]
    [TestCase(3, 80)]
    public void Click_TouchesTheTargetOnLanding_AndThenAtTheClickInterval(int pecks, int intervalMs)
    {
        using var animator = Create(new CursorSnapshot(300, 300, 1));
        animator.Enqueue(CreateCue(500, 300, pecks) with { PeckDurationMs = intervalMs });
        var dipInFlight = StepFlight(animator, out var pose)[^1].Dip;

        var contacts = new List<(int? Number, long AtMs, double Dip)>();
        for (long landedMs = 0; contacts.Count < pecks; landedMs += StepMs)
        {
            if (pose.ContactNumber is not null)
            {
                contacts.Add((pose.ContactNumber, landedMs, pose.Dip));
            }

            animator.TryStep(StepMs, out pose, out _);
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(dipInFlight, Is.GreaterThan(0.8));
        Assert.That(contacts.Select(contact => contact.Number), Is.EqualTo(Enumerable.Range(1, pecks)));
        Assert.That(contacts.Select(contact => contact.Dip), Is.All.EqualTo(1).Within(0.001));
        Assert.That(
            contacts.Select(contact => contact.AtMs),
            Is.EqualTo(Enumerable.Range(0, pecks).Select(i => i * intervalMs)).Within(StepMs * pecks));
    }

    [Test]
    public void Click_LetsTheNextFlightStart_AfterItsLastContact()
    {
        using var animator = Create(new CursorSnapshot(300, 300, 1));
        animator.Enqueue(CreateCue(500, 300, pecks: 2));
        StepFlight(animator, out var pose);
        var between = pose.CanInterrupt;
        while (pose.ContactNumber != 2)
        {
            animator.TryStep(StepMs, out pose, out _);
        }

        animator.Enqueue(CreateCue(900, 300));
        animator.TryStep(StepMs, out var next, out _);

        Assert.That(new[] { between, pose.CanInterrupt, next.Flying }, Is.EqualTo(new[] { false, true, true }));
    }

    [Test]
    public void Drag_HoldsOnLanding_AndFollowsThePull()
    {
        var store = new MemoryCursorPositionStore(new CursorSnapshot(300, 400, 1));
        CursorPose landed, pulled;
        using (var animator = new BirdCursorAnimator(_ => Monitor, store))
        {
            var cue = CreateCue(400, 400, pecks: 0) with { Pull = new PixelPoint(200, 100) };
            animator.Enqueue(cue);
            StepFlight(animator, out landed);
            cue.Visit.Pull(200, 100);
            for (var i = 0; i < 20; i++)
            {
                animator.TryStep(StepMs, out _, out _);
            }

            animator.TryStep(StepMs, out pulled, out _);
            cue.Visit.Dispose();
            animator.TryStep(StepMs, out _, out _);
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(landed.ContactNumber, Is.EqualTo(1));
        Assert.That(pulled.Position, Is.EqualTo(new CursorPoint(600, 500)));
        Assert.That((pulled.Hold, pulled.Facing), Is.EqualTo((1, -1)));
        Assert.That(store.Saved?.Position, Is.EqualTo(new PixelPoint(600, 500)));
    }

    [Test]
    public void Hover_LastsLonger_WhenItIsKeptAlive()
    {
        using var animator = Create(new CursorSnapshot(500, 300, 1), idleHideMs: 5000);
        animator.Enqueue(CreateCue(500, 300));
        StepFlight(animator);

        var poses = new List<CursorPose>();
        while (animator.TryStep(50, out var pose, out _))
        {
            poses.Add(pose);
            if (poses.Count * 50 == 3000)
            {
                animator.KeepAlive();
            }
        }

        animator.KeepAlive();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(poses.Count * 50, Is.EqualTo(8000).Within(300));
        Assert.That(poses[^1].Opacity, Is.LessThan(60));
        Assert.That(poses.Any(pose => pose is { Opacity: 255, LabelOpacity: 0 }), Is.True);
        Assert.That(animator.TryStep(50, out _, out _), Is.False);
    }

    [Test]
    public void Bird_StartsWhereTheLastOneWas()
    {
        var store = new MemoryCursorPositionStore();
        using (var first = new BirdCursorAnimator(_ => Monitor, store))
        {
            first.Enqueue(CreateCue(400, 300));
            StepFlight(first);
        }

        using var second = new BirdCursorAnimator(_ => Monitor, store);
        second.Enqueue(CreateCue(1300, 400));

        Assert.That(StepFlight(second)[0].Position, Is.EqualTo(new CursorPoint(400, 300)));
    }

    [Test]
    public void FileCursorPositionStore_KeepsThePosition_AndTheBirdStaysOnTheScreen()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"whip-pos-{Guid.NewGuid():N}");
        try
        {
            var store = new FileCursorPositionStore(Path.Combine(folder, "cursor-position.json"));
            var before = store.Load();
            store.Save(new CursorSnapshot(4000, -100, -1));
            var after = store.Load();
            using var animator = new BirdCursorAnimator(_ => Monitor, store);
            animator.Enqueue(CreateCue(500, 500));
            animator.TryStep(0, out var first, out _);

            using var scope = Assert.EnterMultipleScope();
            Assert.That(before, Is.Null);
            Assert.That(after, Is.EqualTo(new CursorSnapshot(4000, -100, -1)));
            Assert.That(first.Position, Is.EqualTo(new CursorPoint(1919, 0)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void ClickWithRolls_SpreadsThemEvenlyOverTheWay(int rolls)
    {
        using var animator = Create(new CursorSnapshot(200, 500, 1));
        animator.Enqueue(CreateCue(1400, 500) with { BarrelRolls = rolls });
        var flight = StepFlight(animator, out var landed);
        var upsideDown = flight
            .Where((pose, i) => pose.FlightPitch % 360 <= -175 && flight[i - 1].FlightPitch % 360 > -175)
            .Select(pose => pose.Position.X);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(upsideDown, Is.EqualTo(Enumerable.Range(1, rolls).Select(i => 200 + (1200.0 * i / (rolls + 1))))
            .Within(25));
        Assert.That(landed.ContactNumber, Is.EqualTo(1));
        Assert.That(landed.Position, Is.EqualTo(new CursorPoint(1400, 500)));
    }

    [TestCase(400, 292)]
    [TestCase(30, 138)]
    public void RollInPlace_GoesOverTheTop_UnlessTheScreenEndsThere(int startY, double farthestY)
    {
        using var animator = Create(new CursorSnapshot(600, startY, 1));
        animator.Enqueue(CreateCue(0, 0) with { BarrelRolls = 1, InPlaceRoll = true });
        var roll = StepFlight(animator, out var end);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(roll.MaxBy(pose => Math.Abs(pose.Position.Y - startY)).Position.Y, Is.EqualTo(farthestY).Within(2));
        Assert.That(roll.Max(pose => Math.Abs(pose.FlightPitch)), Is.EqualTo(360).Within(5));
        Assert.That(end.ContactNumber, Is.EqualTo(1));
        Assert.That(end.Position, Is.EqualTo(new CursorPoint(600, startY)));
    }

    [Test]
    public void Bird_FadesGradually_WhenItsTargetGetsCovered()
    {
        var covered = false;
        using var animator = Create(new CursorSnapshot(400, 300, 1), isTargetOccluded: () => covered);
        animator.Enqueue(CreateCue(400, 300));
        StepFlight(animator, out var clear);
        covered = true;
        var opacities = Enumerable.Range(0, 60)
            .Select(_ => animator.TryStep(StepMs, out var pose, out var _) ? (int)pose.Opacity : 0)
            .ToArray();

        using var scope = Assert.EnterMultipleScope();
        Assert.That((clear.Opacity, clear.Occluded), Is.EqualTo((255, false)));
        Assert.That(opacities, Is.Ordered.Descending);
        Assert.That(opacities, Has.Some.InRange(120, 240));
        Assert.That(opacities[^1], Is.InRange(95, 100));
    }

    [Test]
    public void Bird_NeverFlashesUp_WhenItAppearsOverACoveredTarget()
    {
        using var animator = Create(null, isTargetOccluded: () => true);
        animator.Enqueue(CreateCue(600, 300));
        var flight = StepFlight(animator);

        Assert.That(flight.Select(pose => (int)pose.Opacity), Is.All.LessThanOrEqualTo(100));
    }

    private static BirdCursorAnimator Create(
        CursorSnapshot? start,
        double speed = 1,
        int idleHideMs = 20000,
        Func<bool>? isTargetOccluded = null)
    {
        return new BirdCursorAnimator(
            _ => Monitor,
            new MemoryCursorPositionStore(start),
            speed,
            idleHideMs,
            (_, _) => isTargetOccluded?.Invoke() == true);
    }

    private static CursorCue CreateCue(double x, double y, int pecks = 1)
    {
        return new CursorCue(new CursorPoint(x, y), "Demo  ·  Click", pecks, TargetHandle: 100);
    }

    private static List<CursorPose> Fly(int from, int to, int facing = 1, double speed = 1)
    {
        using var animator = Create(new CursorSnapshot(from, 300, facing), speed);
        animator.Enqueue(CreateCue(to, 300));
        return StepFlight(animator);
    }

    private static List<CursorPose> StepFlight(BirdCursorAnimator animator)
    {
        return StepFlight(animator, out _);
    }

    private static List<CursorPose> StepFlight(BirdCursorAnimator animator, out CursorPose landed)
    {
        var flight = new List<CursorPose>();
        while (animator.TryStep(StepMs, out landed, out _) && landed.Flying)
        {
            flight.Add(landed);
        }

        return flight;
    }
}
