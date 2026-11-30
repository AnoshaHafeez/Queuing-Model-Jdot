using JSimulator.Core.Models;

namespace JSimulator.Core.Simulation;

/// <summary>
/// Generates non-negative random variates for a chosen distribution family:
/// Exponential (-mean * ln(1-U)), Poisson (discrete CDF inverse lookup),
/// Uniform (a + (b-a)*U), Normal (Box-Muller), Gamma (Marsaglia-Tsang),
/// and Deterministic.
/// </summary>
public class RandomVariateGenerator
{
    private readonly Random _random;
    private readonly DistributionType _distribution;
    private readonly double _mean;
    private readonly double _variance;
    private readonly double? _uniformMin;
    private readonly double? _uniformMax;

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
    }

    public static RandomVariateGenerator CreateUniform(double min, double max, int? seed = null)
    {
        if (max < min) throw new ArgumentException("Uniform max (b) must be >= min (a).");
        double mean = (min + max) / 2.0;
        double variance = Math.Pow(max - min, 2) / 12.0;
        return new RandomVariateGenerator(DistributionType.Uniform, Math.Max(1e-6, mean), variance, seed, min, max);
    }

    /// <summary>Draws the next random variate.</summary>
    public double Next(bool allowZero = false)
    {
        const double floor = 1e-6;
        double value = _distribution switch
        {
            DistributionType.Deterministic => _mean,
            DistributionType.Exponential => NextExponential(_mean),
            DistributionType.Poisson => NextPoisson(_mean),
            DistributionType.Uniform => NextUniform(_mean, _variance),
            DistributionType.Normal => NextNormal(_mean, _variance),
            DistributionType.Gamma => NextGamma(_mean, _variance),
            _ => NextExponential(_mean)
        };

        if (allowZero || _distribution == DistributionType.Poisson)
            return value < 0 ? 0.0 : value;

        return value < floor ? floor : value;
    }

    private double NextExponential(double mean)
    {
        double u = 1.0 - _random.NextDouble(); // in (0, 1]
        return -mean * Math.Log(u);
    }

    /// <summary>
    /// Inverse-CDF lookup on the discrete Poisson(λ) distribution, matching the
    /// cumulative-probability table method in manual DES notes.
    /// </summary>
    private double NextPoisson(double lambda)
    {
        double u = _random.NextDouble();
        double p = Math.Exp(-lambda);
        double cdf = p;
        int k = 0;

        // Guard upper bound for numerical safety when lambda is large.
        int maxK = Math.Max(100, (int)(lambda + 10 * Math.Sqrt(lambda) + 20));
        while (u > cdf && k < maxK)
        {
            k++;
            p *= lambda / k;
            cdf += p;
        }
        return k;
    }

    /// <summary>
    /// Builds a Poisson cumulative-probability lookup table (for display/inspection).
    /// </summary>
    public static IReadOnlyList<(int Value, double Pmf, double Cdf)> BuildPoissonCdfTable(double lambda)
    {
        var rows = new List<(int, double, double)>();
        double p = Math.Exp(-lambda);
        double cdf = p;
        int k = 0;
        while (cdf < 0.9999 && k < 50)
        {
            rows.Add((k, p, cdf));
            k++;
            p *= lambda / k;
            cdf += p;
        }
        rows.Add((k, p, Math.Min(1.0, cdf)));
        return rows;
    }

    private double NextUniform(double mean, double variance)
    {
        double a, b;
        if (_uniformMin.HasValue && _uniformMax.HasValue)
        {
            a = _uniformMin.Value;
            b = _uniformMax.Value;
        }
        else
        {
            // Var(Uniform(a,b)) = (b-a)^2 / 12  =>  half-width = sqrt(3 * variance)
            double halfWidth = Math.Sqrt(3.0 * variance);
            a = Math.Max(0.0, mean - halfWidth);
            b = mean + halfWidth;
        }
        return a + _random.NextDouble() * (b - a);
    }

    private double NextNormal(double mean, double variance)
    {
        double u1 = 1.0 - _random.NextDouble();
        double u2 = _random.NextDouble();
        double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        return mean + z * Math.Sqrt(variance);
    }

    private double NextGamma(double mean, double variance)
    {
        if (variance <= 0) return mean;

        double shape = (mean * mean) / variance; // k
        double scale = variance / mean;           // theta

        double sample = shape >= 1.0
            ? MarsagliaTsangGamma(shape)
            : MarsagliaTsangGamma(shape + 1.0) * Math.Pow(1.0 - _random.NextDouble(), 1.0 / shape);

        return sample * scale;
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
