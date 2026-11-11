using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

public class DeletionRulesTests
{
    [Fact]
    public void A_second_request_keeps_the_earliest()
    {
        var first = Request(new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
        var later = Request(new DateTime(2026, 10, 2, 0, 0, 0, DateTimeKind.Utc));
        var incoming = Request(new DateTime(2026, 10, 3, 0, 0, 0, DateTimeKind.Utc));

        var kept = DeletionRules.KeepEarliest([later, first], incoming);

        Assert.Equal(first.DeletionRequestID, kept.DeletionRequestID);
    }

    [Fact]
    public void The_first_request_is_the_one_just_created()
    {
        var incoming = Request(new DateTime(2026, 10, 31, 12, 0, 0, DateTimeKind.Utc));

        var kept = DeletionRules.KeepEarliest([], incoming);

        Assert.Same(incoming, kept);
    }

    private static AccountDeletionRequest Request(DateTime requestedAt) => new()
    {
        DeletionRequestID = Guid.NewGuid(),
        RequestedAt = requestedAt
    };
}
