namespace Ward.Rules;

/// <summary>A string hole outside value position of an interpolated CommandText (a name, a SET statement,
/// other SQL text) that code does not fix (<see cref="SqlHoles"/>). New in Ward 0.1.1.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD5002SqlNameInterpolationAnalyzer() : SqlInterpolationAnalyzer(SqlPosition.Other, Descriptors.WD5002);
