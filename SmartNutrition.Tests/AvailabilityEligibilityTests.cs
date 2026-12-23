using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>Shared availability eligibility rules (no DB). Isolated unit coverage.</summary>
public sealed class AvailabilityEligibilityTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Open_window_with_no_blocking_is_eligible()
    {
        Assert.True(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            Now.AddDays(1),
            Now.AddDays(1).AddHours(1),
            Now,
            []));
    }

    [Fact]
    public void Open_window_overlapping_booked_is_excluded()
    {
        var start = Now.AddDays(1);
        var end = start.AddHours(1);
        Assert.False(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            start,
            end,
            Now,
            [(start, end)]));
    }

    [Fact]
    public void Open_window_overlapping_pending_deposit_is_excluded()
    {
        var start = Now.AddDays(2);
        var end = start.AddHours(1);
        Assert.False(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            start.AddMinutes(15),
            end.AddMinutes(15),
            Now,
            [(start, end)]));
    }

    [Fact]
    public void Cancelled_interval_is_not_in_blocking_list_so_window_stays_eligible()
    {
        // Callers must not put Cancelled into the blocking list.
        var start = Now.AddDays(1);
        var end = start.AddHours(1);
        Assert.True(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            start,
            end,
            Now,
            []));
        Assert.Equal(
            ["PendingDeposit", "Booked"],
            AvailabilityEligibility.BlockingAppointmentStatuses);
        Assert.DoesNotContain("Cancelled", AvailabilityEligibility.BlockingAppointmentStatuses);
    }

    [Fact]
    public void Non_overlapping_window_remains_eligible()
    {
        var bookedStart = Now.AddDays(1);
        var bookedEnd = bookedStart.AddHours(1);
        var freeStart = bookedEnd.AddHours(2);
        Assert.True(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            freeStart,
            freeStart.AddHours(1),
            Now,
            [(bookedStart, bookedEnd)]));
    }

    [Fact]
    public void Exact_touching_boundaries_do_not_conflict()
    {
        var bookedStart = Now.AddDays(1);
        var bookedEnd = bookedStart.AddHours(1);
        Assert.False(AvailabilityEligibility.IntervalsOverlap(
            bookedEnd, bookedEnd.AddHours(1), bookedStart, bookedEnd));
        Assert.False(AvailabilityEligibility.IntervalsOverlap(
            bookedStart.AddHours(-1), bookedStart, bookedStart, bookedEnd));
        Assert.True(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            bookedEnd,
            bookedEnd.AddHours(1),
            Now,
            [(bookedStart, bookedEnd)]));
        Assert.True(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            bookedStart.AddHours(-1),
            bookedStart,
            Now,
            [(bookedStart, bookedEnd)]));
    }

    [Fact]
    public void Partial_and_containment_overlaps_are_detected()
    {
        var bookedStart = Now.AddDays(1);
        var bookedEnd = bookedStart.AddHours(2);
        Assert.True(AvailabilityEligibility.IntervalsOverlap(
            bookedStart.AddMinutes(30), bookedEnd.AddMinutes(30), bookedStart, bookedEnd));
        Assert.True(AvailabilityEligibility.IntervalsOverlap(
            bookedStart.AddMinutes(-30), bookedEnd.AddMinutes(30), bookedStart, bookedEnd));
        Assert.True(AvailabilityEligibility.IntervalsOverlap(
            bookedStart.AddMinutes(15), bookedStart.AddMinutes(45), bookedStart, bookedEnd));
    }

    [Fact]
    public void Mode_compatibility_online_inperson_either()
    {
        Assert.True(AvailabilityEligibility.WindowSupportsMode("Online", "Online"));
        Assert.False(AvailabilityEligibility.WindowSupportsMode("Online", "InPerson"));
        Assert.False(AvailabilityEligibility.WindowSupportsMode("InPerson", "Online"));
        Assert.True(AvailabilityEligibility.WindowSupportsMode("InPerson", "InPerson"));
        Assert.True(AvailabilityEligibility.WindowSupportsMode("Either", "Online"));
        Assert.True(AvailabilityEligibility.WindowSupportsMode("Either", "InPerson"));
        Assert.True(AvailabilityEligibility.WindowSupportsMode("Online", null));
    }

    [Fact]
    public void Ended_or_removed_windows_are_not_eligible()
    {
        Assert.False(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            Now.AddHours(-2),
            Now.AddHours(-1),
            Now,
            []));
        Assert.False(AvailabilityEligibility.IsEligibleOpenWindow(
            "Removed",
            Now.AddDays(1),
            Now.AddDays(1).AddHours(1),
            Now,
            []));
    }

    [Fact]
    public void Requested_mode_filters_incompatible_open_windows()
    {
        var start = Now.AddDays(1);
        var end = start.AddHours(1);
        Assert.False(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            start,
            end,
            Now,
            [],
            windowMode: "Online",
            requestedAppointmentMode: "InPerson"));
        Assert.True(AvailabilityEligibility.IsEligibleOpenWindow(
            "Open",
            start,
            end,
            Now,
            [],
            windowMode: "Either",
            requestedAppointmentMode: "InPerson"));
    }
}
