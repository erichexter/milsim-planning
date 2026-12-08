namespace MilsimPlanning.TrackingContract.Tests;

/// <summary>
/// The airsoft-app commit the contract test builds. It is pinned on purpose: a Tracking change cannot
/// turn Planning's CI red unseen, and it cannot turn it green unseen either. To move it, change
/// <see cref="Sha"/>, run the test, and fix Planning or the fake in the same PR. tools/fetch-tracking.sh
/// reads this line, and a test checks the checkout is this commit.
/// </summary>
public static class TrackingPin
{
    public const string Sha = "aed347bc03edfbb86d64b88bc20b6fc5cbc559b8";
}
