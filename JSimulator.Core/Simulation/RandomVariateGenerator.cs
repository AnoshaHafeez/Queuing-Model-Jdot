using JSimulator.Core.Models;

namespace JSimulator.Core.Simulation;

/// <summary>
/// Captures the generated variate together with the underlying uniform random
/// number R and the human-readable formula evaluation for inspection.
/// </summary>
public readonly record struct VariateTrace(double Value, double? RandomNumber, string FormulaTrace);

/// <summary>
/// Generates random variates using standard textbook / course formulas:
/// - Exponential : X = -ln(R) / rate = -mean * ln(R)
/// - Poisson     : Discrete CDF lookup table (P(x) = e^(-λ)·λ^x / x!, stopping when CDF = 1.0000)
/// - Uniform     : X = a + (b - a) * R
/// - Normal      : Box-Muller transform X = mean + Z * σ
/// - Gamma       : Marsaglia-Tsang shape-scale transform
/// - Deterministic: Constant X = mean
/// </summary>
public class RandomVariateGenerator
{
    private readonly Random _random;
    private readonly DistributionType _distribution;
    private readonly double _mean;
    private readonly double _variance;
    private readonly double? _uniformMin;
    private readonly double? _uniformMax;
    private readonly IReadOnlyList<PoissonLookupRow> _poissonTable;

    public IReadOnlyList<PoissonLookupRow> PoissonLookupTable => _poissonTable;

    public RandomVariateGenerator(
        DistributionType distribution,
        double mean,
        double variance,
        int? seed = null,
        double? uniformMin = null,
        double? uniformMax = null)
    {
        if (mean <= 0) throw new ArgumentException("Mean must be greater than 0.", nameof(mean));
        if (variance < 0) throw new ArgumentException("Variance cannot be negative.", nameof(variance));

        _distribution = distribution;
        _mean = mean;
        _variance = variance;
        _uniformMin = uniformMin;
        _uniformMax = uniformMax;
        _random = seed.HasValue ? new Random(seed.Value) : new Random();
        _poissonTable = distribution == DistributionType.Poisson
            ? BuildPoissonCdfLookupTable(mean)
            : Array.Empty<PoissonLookupRow>();
    }

    public static RandomVariateGenerator CreateUniform(double min, double max, int? seed = null)
    {
        if (max < min) throw new ArgumentException("Uniform max (b) must be >= min (a).");
        double mean = (min + max) / 2.0;
        double variance = Math.Pow(max - min, 2) / 12.0;
        return new RandomVariateGenerator(DistributionType.Uniform, Math.Max(1e-6, mean), variance, seed, min, max);
    }

    /// <summary>Draws the next random variate.</summary>
    public double Next(bool allowZero = false) => NextWithTrace(allowZero).Value;

    /// <summary>Draws the next random variate together with R and exact formula trace.</summary>
    public VariateTrace NextWithTrace(bool allowZero = false)
    {
        VariateTrace result = _distribution switch
        {
            DistributionType.Deterministic => new VariateTrace(_mean, null, $"Constant = {_mean:F2}"),
            DistributionType.Exponential => NextExponentialWithTrace(_mean),
            DistributionType.Poisson => NextPoissonFromLookupWithTrace(_poissonTable),
            DistributionType.Uniform => NextUniformWithTrace(_mean, _variance),
            DistributionType.Normal => NextNormalWithTrace(_mean, _variance),
            DistributionType.Gamma => NextGammaWithTrace(_mean, _variance),
            _ => NextExponentialWithTrace(_mean)
        };

        double value = Math.Max(0.0, result.Value);
        string trace = result.FormulaTrace;

        if (_distribution is not DistributionType.Poisson and not DistributionType.Deterministic)
        {
            // Round generated continuous times to 1 decimal place (e.g. 2.41 -> 2.40) so table times add cleanly.
            int decimals = _mean >= 0.25 ? 1 : 2;
            double stepFloor = decimals == 1 ? 0.1 : 0.01;

            double rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
            if (!allowZero && rounded < stepFloor)
                rounded = stepFloor;

            if (Math.Abs(rounded - value) > 1e-6)
                trace = $"{trace} → {rounded:F2}";

            value = rounded;
        }
        else if (!allowZero && _distribution != DistributionType.Poisson && value < 1e-6)
        {
            value = 1e-6;
        }

        return new VariateTrace(value, result.RandomNumber, trace);
    }

    /// <summary>
    /// Builds the exact Poisson CDF lookup table stopping when 4-decimal CDF reaches 1.0000:
    /// P(X = x) = e^(-λ) · λ^x / x!, CumProb(x) = Σ P(i), CumProbLookup(x) = prev CumProb + 0.0001.
    /// </summary>
    public static IReadOnlyList<PoissonLookupRow> BuildPoissonCdfLookupTable(double lambda)
    {
        if (lambda <= 0) throw new ArgumentException("Poisson λ must be > 0.", nameof(lambda));

        var rows = new List<PoissonLookupRow>();
        double pmf = Math.Exp(-lambda);
        double cdf = pmf;
        double prevRoundedCdf = 0.0;

        const int safetyMaxRows = 500;
        for (int x = 0; x < safetyMaxRows; x++)
        {
            double roundedCdf = Math.Min(1.0, Math.Round(cdf, 4, MidpointRounding.AwayFromZero));
            double lookupStart = x == 0
                ? 0.0
                : Math.Min(roundedCdf, Math.Round(prevRoundedCdf + 0.0001, 4, MidpointRounding.AwayFromZero));

            rows.Add(new PoissonLookupRow(
                Value: x,
                Pmf: pmf,
                CumulativeProb: roundedCdf,
                CumProbLookup: lookupStart));

            if (roundedCdf >= 1.0)
                break;

            prevRoundedCdf = roundedCdf;
            pmf *= lambda / (x + 1);
            cdf += pmf;
        }

        return rows;
    }

    // Standard Exponential Formula: X = -ln(R) / rate = -mean * ln(R), with R in (0, 1].
    private VariateTrace NextExponentialWithTrace(double mean)
    {
        double r = 1.0 - _random.NextDouble();
        double rate = 1.0 / mean;
        double x = -Math.Log(r) / rate;
        string formula = $"-ln({r:F4}) / {rate:F4} = {x:F3}";
        return new VariateTrace(x, r, formula);
    }

    // Poisson CDF Table Lookup: round R to 4 decimals and match [CumProbLookup, CumulativeProb].
    private VariateTrace NextPoissonFromLookupWithTrace(IReadOnlyList<PoissonLookupRow> table)
    {
        double r = Math.Round(_random.NextDouble(), 4, MidpointRounding.AwayFromZero);
        PoissonLookupRow matched = table[^1];

        for (int i = 0; i < table.Count; i++)
        {
            if (r <= table[i].CumulativeProb)
            {
                matched = table[i];
                break;
            }
        }

        string formula = $"Lookup(R={r:F4} in [{matched.CumProbLookup:F4}, {matched.CumulativeProb:F4}]) -> x = {matched.Value}";
        return new VariateTrace(matched.Value, r, formula);
    }

    // Standard Uniform Formula: X = a + (b - a) * R, with R in [0, 1).
    private VariateTrace NextUniformWithTrace(double mean, double variance)
    {
        var (a, b) = ResolveUniformBounds(mean, variance);
        double r = _random.NextDouble();
        double x = a + (b - a) * r;
        string formula = $"{a:F2} + ({b:F2} - {a:F2}) × {r:F4} = {x:F3}";
        return new VariateTrace(x, r, formula);
    }

    private (double Min, double Max) ResolveUniformBounds(double mean, double variance)
    {
        if (_uniformMin.HasValue && _uniformMax.HasValue)
            return (_uniformMin.Value, _uniformMax.Value);

        double halfWidth = Math.Sqrt(3.0 * variance);
        return (Math.Max(0.0, mean - halfWidth), mean + halfWidth);
    }

    // Box-Muller Normal Formula: Z = sqrt(-2*ln(u1))*cos(2*pi*u2), X = mean + Z * sigma.
    private VariateTrace NextNormalWithTrace(double mean, double variance)
    {
        double u1 = 1.0 - _random.NextDouble();
        double u2 = _random.NextDouble();
        double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        double sigma = Math.Sqrt(variance);
        double x = mean + z * sigma;
        string formula = $"{mean:F2} + ({z:F3}) × {sigma:F2} = {x:F3}";
        return new VariateTrace(x, u1, formula);
    }

    // Marsaglia-Tsang Gamma Formula: X = scale * Gamma(shape).
    private VariateTrace NextGammaWithTrace(double mean, double variance)
    {
        if (variance <= 0)
            return new VariateTrace(mean, null, $"Constant = {mean:F3}");

        double shape = (mean * mean) / variance;
        double scale = variance / mean;

        double sample = shape >= 1.0
            ? MarsagliaTsangGamma(shape)
            : MarsagliaTsangGamma(shape + 1.0) * Math.Pow(1.0 - _random.NextDouble(), 1.0 / shape);

        double x = sample * scale;
        string formula = $"Gamma(k={shape:F2}, θ={scale:F2}) = {x:F3}";
        return new VariateTrace(x, null, formula);
    }

    private double MarsagliaTsangGamma(double shape)
    {
        double d = shape - 1.0 / 3.0;
        double c = 1.0 / Math.Sqrt(9.0 * d);

        while (true)
        {
            double x, v;
            do
            {
                double u1 = 1.0 - _random.NextDouble();
                double u2 = 1.0 - _random.NextDouble();
                x = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
                v = 1.0 + c * x;
            } while (v <= 0);

            v = v * v * v;
            double uFinal = _random.NextDouble();

            if (uFinal < 1.0 - 0.0331 * (x * x) * (x * x)) return d * v;
            if (Math.Log(uFinal) < 0.5 * x * x + d * (1.0 - v + Math.Log(v))) return d * v;
        }
    }
}
