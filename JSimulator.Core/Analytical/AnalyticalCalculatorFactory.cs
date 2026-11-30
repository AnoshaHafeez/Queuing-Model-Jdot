using JSimulator.Core.Models;

namespace JSimulator.Core.Analytical;

/// <summary>
/// Central dispatcher for all single- and multi-server analytical queueing models.
/// </summary>
public static class AnalyticalCalculatorFactory
{
    public static readonly string[] AllModelTypes =
    {
        "M/M/1", "M/G/1", "G/G/1",
        "M/M/c", "M/G/c", "G/G/c"
    };

    public static bool IsMultiServer(string modelType) =>
        modelType is "M/M/c" or "M/G/c" or "G/G/c";

    /// <summary>
    /// Infers the matching Kendall model (M/M/1, M/G/1, G/G/1, M/M/c, M/G/c, G/G/c)
    /// from the arrival/service distributions and server count.
    /// Exponential and Poisson arrivals represent Markovian ("M") arrivals;
    /// Exponential service represents Markovian ("M") service; all others are General ("G").
    /// </summary>
    public static string InferModelType(QueueInput input)
    {
        bool arrivalIsM = input.ArrivalDistribution is DistributionType.Exponential or DistributionType.Poisson;
        bool serviceIsM = input.ServiceDistribution == DistributionType.Exponential;
        bool multi = input.ServerCount > 1;

        return (arrivalIsM, serviceIsM, multi) switch
        {
            (true, true, false) => "M/M/1",
            (true, false, false) => "M/G/1",
            (false, _, false) => "G/G/1",
            (true, true, true) => "M/M/c",
            (true, false, true) => "M/G/c",
            (false, _, true) => "G/G/c"
        };
    }

    public static QueueMetrics Calculate(string modelType, QueueInput input) => modelType switch
    {
        "M/M/1" => MM1Calculator.Calculate(input),
        "M/G/1" => MG1Calculator.Calculate(input),
        "G/G/1" => GG1Calculator.Calculate(input),
        "M/M/c" => MMcCalculator.Calculate(input),
        "M/G/c" => MGcCalculator.Calculate(input),
        "G/G/c" => GGcCalculator.Calculate(input),
        _ => throw new ArgumentException($"Unknown queueing model '{modelType}'.", nameof(modelType))
    };

    public static QueueMetrics CalculateFromInput(QueueInput input) =>
        Calculate(InferModelType(input), input);
}
