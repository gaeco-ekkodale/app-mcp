// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Globalization;

using Gaeco.Mcp.Api.Tools;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// Flattening provider values into culture-independent strings.
/// </summary>
public class NormalizeTests
{
    [Fact]
    public void Formats_a_date_as_iso_date()
    {
        WithCulture("en-US", () =>
            GaecoTools.Normalize(new DateOnly(2026, 3, 7)).ShouldBe("2026-03-07"));
    }

    [Fact]
    public void Formats_a_time_with_seconds_and_without_trailing_fraction()
    {
        WithCulture("en-US", () =>
            GaecoTools.Normalize(new TimeOnly(14, 30)).ShouldBe("14:30:00"));
    }

    [Fact]
    public void Keeps_the_fraction_of_a_time()
    {
        WithCulture("de-DE", () =>
            GaecoTools.Normalize(new TimeOnly(9, 5, 3, 250)).ShouldBe("09:05:03.25"));
    }

    [Fact]
    public void Formats_an_interval_in_constant_format()
    {
        WithCulture("de-DE", () =>
            GaecoTools.Normalize(new TimeSpan(1, 2, 3, 4, 500)).ShouldBe("1.02:03:04.5000000"));
    }

    private static void WithCulture(string name, Action assertion)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        try
        {
            assertion();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
