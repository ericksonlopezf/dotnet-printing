// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using EricksonLopez.Printing.Showcase.Levels;

namespace EricksonLopez.Printing.Showcase;

public static class Program
{
    private static readonly ILevel[] _levels =
    [
        new Level00Conceptual(),
        new Level01QuickStart(),
        new Level02FullConfiguration(),
        new Level03RealWorldUseCases(),
        new Level04AdvancedIntegration(),
        new Level05ProcessingAndConcurrency(),
        new Level06ErrorHandlingAndClassification(),
        new Level07ScalabilityAndThroughput(),
        new Level08CustomizationAndExtensibility(),
        new Level09RemoteDispatchSignalR(),
        new Level10EnterpriseArchitecture(),
        new Level11ApiCoverageGate()
    ];

    public static async Task<int> Main(string[] args)
    {
        PrintBanner();

        try
        {
            if (ShouldRunAll(args))
            {
                return await RunAllLevelsAsync();
            }

            if (args.Length > 0)
            {
                var requested = TryResolveLevel(args[0]);
                if (requested is null)
                {
                    Console.WriteLine($"Unknown level argument '{args[0]}'. Use --all (-a) or level 00..11.");
                    return 1;
                }

                await RunSingleLevelAsync(requested);
                return 0;
            }

            if (Console.IsInputRedirected)
            {
                return await RunAllLevelsAsync();
            }

            return await RunInteractiveMenuAsync();
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"\n[FATAL] Error in Showcase execution: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            Console.ResetColor();
            return 1;
        }
    }

    private static bool ShouldRunAll(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Equals("--all", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("-a", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static ILevel? TryResolveLevel(string token)
    {
        var normalized = token.Trim().ToLowerInvariant();
        if (normalized.StartsWith("level", StringComparison.Ordinal))
        {
            normalized = normalized["level".Length..];
        }

        if (int.TryParse(normalized, out var levelNumber))
        {
            foreach (var level in _levels)
            {
                if (level.LevelNumber == levelNumber)
                {
                    return level;
                }
            }
        }

        return normalized switch
        {
            "conceptual" => _levels[0],
            "quickstart" => _levels[1],
            "config" or "configuration" => _levels[2],
            "usecases" or "realworld" => _levels[3],
            "integration" or "imaging" => _levels[4],
            "concurrency" or "processing" => _levels[5],
            "errors" or "resilience" => _levels[6],
            "scalability" or "throughput" => _levels[7],
            "customization" or "extensibility" => _levels[8],
            "signalr" or "dispatch" => _levels[9],
            "enterprise" or "status" => _levels[10],
            "gate" or "coverage" => _levels[11],
            _ => null
        };
    }

    private static async Task<int> RunAllLevelsAsync()
    {
        var totalStopwatch = Stopwatch.StartNew();

        foreach (var level in _levels)
        {
            var levelSw = Stopwatch.StartNew();
            await level.RunAsync();
            levelSw.Stop();
            Console.WriteLine($"  [Timing] Level {level.LevelNumber:D2} ({level.Title}) finished in {levelSw.ElapsedMilliseconds} ms.");
        }

        totalStopwatch.Stop();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("\n================================================================================");
        Console.WriteLine($"  SUMMARY: All {_levels.Length} levels (00..11) executed successfully.");
        Console.WriteLine($"  Total Showcase execution time: {totalStopwatch.ElapsedMilliseconds} ms");
        Console.WriteLine("================================================================================\n");
        Console.ResetColor();
        return 0;
    }

    private static async Task RunSingleLevelAsync(ILevel level)
    {
        var sw = Stopwatch.StartNew();
        await level.RunAsync();
        sw.Stop();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"\n  [SUMMARY] Level {level.LevelNumber:D2} ({level.Title}) completed in {sw.ElapsedMilliseconds} ms.\n");
        Console.ResetColor();
    }

    private static async Task<int> RunInteractiveMenuAsync()
    {
        while (true)
        {
            if (!Console.IsOutputRedirected)
            {
                Console.Clear();
            }

            PrintBanner();
            Console.WriteLine("Select a level to execute:");
            foreach (var level in _levels)
            {
                Console.WriteLine($"  [{level.LevelNumber:D2}] {level.Title}");
            }

            Console.WriteLine("  [A]  Run all levels sequentially");
            Console.WriteLine("  [Q]  Quit");
            Console.Write("\nChoice: ");

            var input = Console.ReadLine();
            if (input is null || input.Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            if (input.Equals("a", StringComparison.OrdinalIgnoreCase) || input.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                await RunAllLevelsAsync();
            }
            else
            {
                var selected = TryResolveLevel(input);
                if (selected is not null)
                {
                    await RunSingleLevelAsync(selected);
                }
                else
                {
                    Console.WriteLine($"Invalid selection '{input}'.");
                }
            }

            Console.WriteLine("Press Enter to continue...");
            _ = Console.ReadLine();
        }
    }

    private static void PrintBanner()
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine(@"
╔══════════════════════════════════════════════════════════════════════════════════╗
║               ERICKSONLOPEZ.PRINTING — OFFICIAL SHOWCASE                         ║
║               Reference Implementation & Executable Documentation                ║
╚══════════════════════════════════════════════════════════════════════════════════╝
");
        Console.ResetColor();
    }
}
