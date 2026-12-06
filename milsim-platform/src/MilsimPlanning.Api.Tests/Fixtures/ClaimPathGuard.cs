using System.Net;
using FluentAssertions;

namespace MilsimPlanning.Api.Tests.Fixtures;

/// <summary>
/// THE CHECK EVERY CLAIM PATH MUST PASS (#990).
///
/// <para>Tracking's <c>REQUIRE_CONFIRMED_EMAIL</c> is off in production, so anybody can register
/// any address. The only thing stopping the first person who registers a rostered email from
/// taking that player's place is that Planning confirms the address itself and no claim path
/// accepts an unconfirmed account.</para>
///
/// <para>That is a rule spread across every path that grants a place — pasted rows (#1002), link
/// joins (#1005), co-leader invites (#1010) — and a rule enforced in three hand-written places is
/// a rule that will be enforced in two of them. So this exists: when one of those paths lands, its
/// tests call <see cref="RefusesAnUnconfirmedAccountAsync"/> and the gap shows up as a failing
/// test rather than as somebody else's place being taken.</para>
///
/// <para>It asserts the SHAPE of the refusal as well as the fact of it: a 403 with the
/// <c>emailNotConfirmed</c> reason, because the web app keys on that reason to offer the code
/// form. A path that refuses with a bare 403, or a 401, leaves the person with no way forward and
/// no idea why.</para>
/// </summary>
public static class ClaimPathGuard
{
    /// <summary>
    /// Calls <paramref name="attemptClaim"/> as a signed-in but UNCONFIRMED account and insists it
    /// is refused with 403 emailNotConfirmed.
    /// </summary>
    /// <param name="what">The path being checked, for the failure message: "a pasted row", "a link join".</param>
    public static async Task RefusesAnUnconfirmedAccountAsync(
        string what,
        Func<HttpClient, Task<HttpResponseMessage>> attemptClaim,
        PlanningApiFactory factory)
    {
        (_, _, HttpClient unconfirmed, _) = await factory.NewUserAsync();

        using HttpResponseMessage res = await attemptClaim(unconfirmed);

        res.StatusCode.Should().Be(
            HttpStatusCode.Forbidden,
            "an unconfirmed account must not be able to claim {0}: Tracking does not require a confirmed " +
            "email, so without this the first person to register a rostered address takes that player's place",
            what);

        string body = await res.Content.ReadAsStringAsync();
        body.Should().Contain(
            "emailNotConfirmed",
            "the refusal must carry the reason the web app keys on to offer the code form; a bare 403 " +
            "leaves the person stuck with no way forward ({0})",
            what);
    }

    /// <summary>
    /// The other half, and the one that catches a gate applied too widely: the same call must
    /// SUCCEED once the account is confirmed. Without it, "refuses everybody" passes the check
    /// above and the feature is simply broken.
    /// </summary>
    public static async Task AllowsAConfirmedAccountAsync(
        string what,
        Func<HttpClient, Task<HttpResponseMessage>> attemptClaim,
        PlanningApiFactory factory,
        Guid? joiningPlanId = null)
    {
        (_, string email, HttpClient confirmed, _) = await factory.NewUserAsync();
        await factory.ConfirmEmailAsync(confirmed, email, joiningPlanId);

        using HttpResponseMessage res = await attemptClaim(confirmed);

        res.StatusCode.Should().NotBe(
            HttpStatusCode.Forbidden,
            "a confirmed account must be able to claim {0}; a gate that refuses everybody passes the " +
            "unconfirmed check and still breaks the product",
            what);
    }
}
