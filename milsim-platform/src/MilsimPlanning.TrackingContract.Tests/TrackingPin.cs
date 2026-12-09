namespace MilsimPlanning.TrackingContract.Tests;

/// <summary>
/// The airsoft-app commit the contract test builds. It is pinned on purpose: a Tracking change cannot
/// turn Planning's CI red unseen, and it cannot turn it green unseen either. To move it, change
/// <see cref="Sha"/>, run the test, and fix Planning or the fake in the same PR. tools/fetch-tracking.sh
/// reads this line, and a test checks the checkout is this commit.
/// </summary>
public static class TrackingPin
{
    public const string Sha = "432e3247509a92314cdb34c225d78dac4f85ed7c";
}
