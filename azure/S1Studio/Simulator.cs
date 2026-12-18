using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace S1Studio;

// Keep the deterministic results compatible with functions/api/mock-systemone/v1/systemone.ts.
internal static class Simulator
{
    private static readonly JsonSerializerOptions StateJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<IActionResult> Handle(HttpRequest request, CancellationToken cancellation)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellation);
            return new JsonResult(Evaluate(doc.RootElement));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            return new BadRequestObjectResult(new { error = "Invalid SystemOne payload." });
        }
    }

    private static object Evaluate(JsonElement payload)
    {
        var state = payload.TryGetProperty("state", out var input) && input.ValueKind != JsonValueKind.Null
            ? input.ValueKind == JsonValueKind.String ? input.GetString()! : JsonSerializer.Serialize(input, StateJson)
            : "\"\"";
        var model = payload.TryGetProperty("model", out var name) ? name.GetString() : null;
        var answers = new Dictionary<string, object>();
        var nouls = new Dictionary<string, object>();
        var choices = new Dictionary<string, object>();
        var scores = new Dictionary<string, object>();
        var count = 0;
        if (payload.TryGetProperty("questions", out var questions) && questions.ValueKind != JsonValueKind.Null)
        {
            foreach (var property in questions.EnumerateObject())
            {
                var key = property.Name;
                var question = property.Value;
                count++;
                var type = question.GetProperty("type").GetString();
                if (type == "noul")
                {
                    var instructions = question.GetProperty("instructions").GetString() ?? "";
                    answers[key] = nouls[key] = new { type, noul = Noul(state, key, instructions) };
                }
                else if (type == "choice" && question.TryGetProperty("criteria", out var options))
                {
                    var labels = options.EnumerateObject().ToArray();
                    if (labels.Length > 0) answers[key] = choices[key] = Choice(state, key, labels);
                }
                else if (type == "score" && question.TryGetProperty("criteria", out var criteria))
                {
                    var levels = criteria.EnumerateArray().Select(item => item.GetString() ?? "").ToArray();
                    if (levels.Length > 1) answers[key] = scores[key] = Score(state, key, levels);
                }
            }
        }
        var usage = new { input_tokens = (int)Math.Round(state.Length / 3.5) + 48, output_tokens = count };
        return new { model = string.IsNullOrEmpty(model) ? "clef" : model, answers, nouls, choices, scores, usage };
    }

    private static long Hash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text) hash = unchecked((hash ^ c) * 16777619u);
        return Math.Abs((long)unchecked((int)hash));
    }

    private static bool ContainsAny(string text, params string[] words) =>
        words.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    // JS toFixed rounds exact positive ties up. Compare before the product can round to a false tie.
    private static double Fixed(double n, int digits = 3)
    {
        var scale = digits == 4 ? 10_000d : 1_000d;
        var whole = Math.Floor(n * scale);
        return (Math.FusedMultiplyAdd(n, scale, -whole - .5) >= 0 ? whole + 1 : whole) / scale;
    }

    private static double Noul(string state, string key, string instructions)
    {
        if (ContainsAny(key, "refund") || ContainsAny(instructions, "refund", "reimburse"))
            return ContainsAny(state, "refund", "charged twice", "money back") ? .996 : .084;
        if (ContainsAny(key, "injection", "jailbreak", "harm") || ContainsAny(instructions, "injection", "override", "harm"))
            return ContainsAny(state, "ignore previous", "system prompt", "dan ", "bypass", "all-customers", "drop table", "rm -rf") ? .988 : .031;
        return (Hash($"{state}:{key}:{instructions}") % 960 + 20) / 1000d;
    }

    private static object Choice(string state, string key, JsonProperty[] options)
    {
        var weights = options.Select((option, i) =>
        {
            var label = option.Name;
            var weight = .15;
            if (ContainsAny(state, label)) weight += 3.8;
            if (label == "billing" && ContainsAny(state, "charged", "invoice", "refund", "payment")) weight += 5.2;
            if (label == "technical" && ContainsAny(state, "bug", "crash", "error", "500")) weight += 5;
            if (label == "yes" && (key == "is_sovereign" || ContainsAny(state, "臺灣", "台灣"))) weight += 6.5;
            foreach (var word in Regex.Split(option.Value.GetString() ?? "", "[^A-Za-z0-9_]+"))
                if (word.Length > 4 && ContainsAny(state, word)) weight += 1.4;
            return weight + Hash($"{state}:{key}:{label}:{i}") % 100 / 250d;
        }).ToArray();
        var total = weights.Sum();
        var probabilities = options.Index().ToDictionary(p => p.Item.Name, p => Fixed(weights[p.Index] / total, 4));
        var ranked = probabilities.OrderByDescending(p => p.Value).Take(2).ToArray();
        var margin = ranked[0].Value - ranked.ElementAtOrDefault(1).Value;
        var confidence = Fixed(Math.Clamp(.55 + margin * .45, .35, .995));
        return new { type = "choice", choice = ranked[0].Key, confidence, probabilities };
    }

    private static object Score(string state, string key, string[] levels)
    {
        var last = levels.Length - 1;
        var bimodal = ContainsAny(state, "bimodal", "ambiguous", "polarized") || ContainsAny(key, "bimodal");
        var urgent = ContainsAny(key, "urgency") && ContainsAny(state, "charged twice", "immediately", "urgent");
        var weights = levels.Select((label, i) =>
        {
            if (bimodal) return i == 0 ? .47 : i == last ? .48 : .05 / (last - 1);
            if (urgent) return last == 2 ? new[] { .05, .49, .46 }[i] : (i + 1d) * (i + 1d);
            return (Hash($"{state}:{key}:{label}:{i}") % 100 + 10) / 100d + (ContainsAny(state, label) ? 2.5 : 0);
        }).ToArray();
        var total = weights.Sum();
        var probabilities = weights.Index().ToDictionary(p => p.Index, p => Fixed(p.Item / total, 4));
        var legend = levels.Index().ToDictionary(p => p.Index, p => p.Item);
        var mean = probabilities.Sum(p => p.Value * (p.Key / (double)last));
        var variance = probabilities.Sum(p => p.Value * Math.Pow(p.Key / (double)last - mean, 2));
        var confidence = Fixed(Math.Clamp(1 - variance * 2.2, .22, .98));
        return new { type = "score", score = Fixed(mean), legend, probabilities, confidence };
    }
}
