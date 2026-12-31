using ToolsBox.Core.WorkCountdown;

namespace ToolsBox.Core.Tests.WorkCountdown;

public sealed class CountdownWanderMotionTests
{
    [Fact]
    public void MotionEngine_ExposesTheApprovedUiContract()
    {
        var type = typeof(CountdownCalculator).Assembly.GetType(
            "ToolsBox.Core.WorkCountdown.CountdownWanderMotion");

        Assert.NotNull(type);
        Assert.NotNull(type.GetConstructor([typeof(double), typeof(double)]));
        foreach (var property in new[] { "Position", "MaximumX", "FacingRight", "IsWalking" })
        {
            Assert.NotNull(type.GetProperty(property));
        }
        Assert.NotNull(type.GetMethod("Resize", [typeof(double), typeof(double)]));
        Assert.NotNull(type.GetMethod("Advance", [typeof(TimeSpan)]));
    }

    [Fact]
    public void FirstPositiveBounds_CenterTheCharacterAndStartResting()
    {
        var motion = new CountdownWanderMotion();

        motion.Resize(260, 128);

        Assert.Equal(132, motion.MaximumX);
        Assert.Equal(66, motion.Position);
        Assert.True(motion.FacingRight);
        Assert.False(motion.IsWalking);
    }

    [Fact]
    public void DefaultRestDuration_KeepsTheCharacterStillForOnePointSixSeconds()
    {
        var motion = new CountdownWanderMotion();
        motion.Resize(260, 128);

        for (var tick = 0; tick < 6; tick++)
        {
            motion.Advance(TimeSpan.FromMilliseconds(250));
        }
        Assert.False(motion.IsWalking);
        Assert.Equal(66, motion.Position);

        motion.Advance(TimeSpan.FromMilliseconds(101));
        Assert.True(motion.IsWalking);
        Assert.InRange(motion.Position, 66, 66.03);
    }

    [Fact]
    public void Resting_UsesElapsedTimeBeforeWalkingAtTheConfiguredSpeed()
    {
        var motion = new CountdownWanderMotion(24, 0.5);
        motion.Resize(260, 128);

        motion.Advance(TimeSpan.FromMilliseconds(250));
        Assert.False(motion.IsWalking);
        Assert.Equal(66, motion.Position);

        motion.Advance(TimeSpan.FromMilliseconds(250));
        Assert.True(motion.IsWalking);
        Assert.Equal(66, motion.Position);

        motion.Advance(TimeSpan.FromMilliseconds(250));
        Assert.Equal(72, motion.Position, 6);
    }

    [Fact]
    public void EndOfRest_OnlyMovesForTheRemainingTimeInTheTick()
    {
        var motion = new CountdownWanderMotion(24, 0.1);
        motion.Resize(260, 128);

        motion.Advance(TimeSpan.FromMilliseconds(250));

        Assert.True(motion.IsWalking);
        Assert.Equal(69.6, motion.Position, 6);
    }

    [Fact]
    public void ReachingTheRightEdge_PausesAndThenWalksLeft()
    {
        var motion = new CountdownWanderMotion(24, 0.25);
        motion.Resize(140, 128);
        motion.Advance(TimeSpan.FromMilliseconds(250));

        motion.Advance(TimeSpan.FromMilliseconds(250));

        Assert.Equal(12, motion.Position);
        Assert.False(motion.IsWalking);
        Assert.False(motion.FacingRight);

        motion.Advance(TimeSpan.FromMilliseconds(250));
        Assert.True(motion.IsWalking);
        Assert.Equal(12, motion.Position);

        motion.Advance(TimeSpan.FromMilliseconds(250));
        Assert.Equal(6, motion.Position);
        Assert.False(motion.FacingRight);
    }

    [Fact]
    public void ReachingTheLeftEdge_PausesFacingBackIntoTheCard()
    {
        var motion = new CountdownWanderMotion(24, 0);
        motion.Resize(140, 128);

        for (var tick = 0; tick < 3; tick++)
        {
            motion.Advance(TimeSpan.FromMilliseconds(250));
        }

        Assert.Equal(0, motion.Position);
        Assert.True(motion.FacingRight);
        Assert.False(motion.IsWalking);
    }

    [Theory]
    [InlineData(128, 128)]
    [InlineData(90, 128)]
    [InlineData(0, 128)]
    [InlineData(-1, 128)]
    [InlineData(260, -1)]
    [InlineData(double.NaN, 128)]
    [InlineData(double.PositiveInfinity, 128)]
    [InlineData(260, double.NaN)]
    [InlineData(260, double.NegativeInfinity)]
    public void InvalidOrInsufficientBounds_StayFiniteAndIdle(double areaWidth, double groupWidth)
    {
        var motion = new CountdownWanderMotion(24, 0);

        motion.Resize(areaWidth, groupWidth);
        motion.Advance(TimeSpan.FromDays(30));

        Assert.Equal(0, motion.MaximumX);
        Assert.Equal(0, motion.Position);
        Assert.False(motion.IsWalking);
    }

    [Fact]
    public void ShrinkingTheArea_ClampsThePositionAndFacesInwardsWhileResting()
    {
        var motion = new CountdownWanderMotion(24, 0);
        motion.Resize(260, 128);
        motion.Advance(TimeSpan.FromMilliseconds(250));

        motion.Resize(160, 128);

        Assert.Equal(32, motion.MaximumX);
        Assert.Equal(32, motion.Position);
        Assert.False(motion.FacingRight);
        Assert.False(motion.IsWalking);
    }

    [Fact]
    public void NormalResize_PreservesAnInBoundsPosition()
    {
        var motion = new CountdownWanderMotion(24, 0);
        motion.Resize(260, 128);
        motion.Advance(TimeSpan.FromMilliseconds(250));

        motion.Resize(300, 128);

        Assert.Equal(172, motion.MaximumX);
        Assert.Equal(72, motion.Position);
        Assert.True(motion.IsWalking);
    }

    [Fact]
    public void LosingAllSpace_StopsMotionAndReturningSpaceCentersAgain()
    {
        var motion = new CountdownWanderMotion(24, 0);
        motion.Resize(260, 128);
        motion.Advance(TimeSpan.FromMilliseconds(250));

        motion.Resize(0, 128);
        Assert.False(motion.IsWalking);
        Assert.Equal(0, motion.Position);

        motion.Resize(300, 128);
        Assert.Equal(86, motion.Position);
        Assert.False(motion.IsWalking);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void InvalidSpeed_IsRejected(double speed)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CountdownWanderMotion(speed));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void InvalidRestDuration_IsRejected(double pauseSeconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CountdownWanderMotion(pauseSeconds: pauseSeconds));
    }

    [Fact]
    public void NegativeAndZeroElapsedTime_DoNotMoveOrChangeWalkingState()
    {
        var motion = new CountdownWanderMotion(24, 0);
        motion.Resize(260, 128);

        motion.Advance(TimeSpan.FromSeconds(-1));
        motion.Advance(TimeSpan.Zero);

        Assert.Equal(66, motion.Position);
        Assert.False(motion.IsWalking);
    }

    [Fact]
    public void LongElapsedTime_IsCappedToAvoidAResumeJump()
    {
        var motion = new CountdownWanderMotion(24, 0);
        motion.Resize(400, 128);

        motion.Advance(TimeSpan.MaxValue);

        Assert.Equal(142, motion.Position);
        Assert.True(motion.IsWalking);
    }

    [Fact]
    public void RepeatedStepsAndResizes_KeepTheWholeGroupInsideTheAvailableArea()
    {
        var motion = new CountdownWanderMotion(24, 0.05);
        motion.Resize(260, 128);
        var sawLeft = false;
        var sawRight = false;
        var sawRest = false;

        for (var tick = 0; tick < 10000; tick++)
        {
            if (tick % 79 == 0)
            {
                motion.Resize(130 + tick % 160, 128);
            }
            motion.Advance(TimeSpan.FromMilliseconds(40));
            Assert.True(double.IsFinite(motion.Position));
            Assert.InRange(motion.Position, 0, motion.MaximumX);
            sawLeft |= !motion.FacingRight;
            sawRight |= motion.FacingRight;
            sawRest |= !motion.IsWalking;
        }

        Assert.True(sawLeft);
        Assert.True(sawRight);
        Assert.True(sawRest);
    }
}
