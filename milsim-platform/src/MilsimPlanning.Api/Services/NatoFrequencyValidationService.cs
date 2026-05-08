using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Services;

/// <summary>
/// Validates NATO radio frequencies for VHF (30.025–87.975 MHz and 136.000–173.975 MHz)
/// and UHF (225.025–399.975 MHz) with mandatory 25 kHz channel spacing.
/// </summary>
public class NatoFrequencyValidationService
{
    // VHF Low: 30.025–87.975 MHz (first valid channel above 30.000)
    private const decimal VhfLowMin = 30.025m;
    private const decimal VhfLowMax = 87.975m;

    // VHF High: 136.000–173.975 MHz (military VHF high band)
    private const decimal VhfHighMin = 136.000m;
    private const decimal VhfHighMax = 173.975m;

    // UHF: 225.025–399.975 MHz (boundaries exclusive of 225.000 and 400.000)
    private const decimal UhfMin = 225.025m;
    private const decimal UhfMax = 399.975m;

    /// <summary>
    /// Validates that a frequency is within NATO range for the given scope and aligns to 25 kHz.
    /// Throws <see cref="ArgumentException"/> if invalid and <paramref name="overrideValidation"/> is false.
    /// If <paramref name="overrideValidation"/> is true, validation is skipped.
    /// </summary>
    public void Validate(decimal frequency, ChannelScope scope, bool overrideValidation = false)
    {
        if (overrideValidation) return;

        if (scope == ChannelScope.UHF)
        {
            if (frequency < UhfMin || frequency > UhfMax)
                throw new ArgumentException(
                    $"Frequency {frequency} MHz is out of range for UHF (225.025–399.975 MHz).");
        }
        else // VHF
        {
            var inVhfLow = frequency >= VhfLowMin && frequency <= VhfLowMax;
            var inVhfHigh = frequency >= VhfHighMin && frequency <= VhfHighMax;
            if (!inVhfLow && !inVhfHigh)
                throw new ArgumentException(
                    $"Frequency {frequency} MHz is out of range for VHF (30.025–87.975 or 136.000–173.975 MHz).");
        }

        // 25 kHz alignment check: (freq * 1000) % 25 == 0
        var thousandths = Math.Round(frequency * 1000m);
        if (thousandths % 25 != 0)
            throw new ArgumentException(
                $"Frequency {frequency} MHz does not align to 25 kHz spacing. " +
                "Must be a multiple of 0.025 MHz (e.g. 36.500, 36.525).");
    }
}
