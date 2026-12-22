using System.Globalization;
using System.Threading;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    public class JsonTests
    {
        [Test]
        public void Parse_AllValueKinds()
        {
            var n = JsonParser.Parse("{\"a\": 1, \"b\": -2.5e3, \"c\": \"s\", \"d\": true, \"e\": false, \"f\": null, \"g\": [1, 2, 3], \"h\": {\"x\": \"y\"}}");
            Assert.IsTrue(n.IsObject);
            Assert.AreEqual(8, n.Count);
            Assert.AreEqual(1, n.GetInt("a")); Assert.IsTrue(n["a"].IsInteger);
            Assert.AreEqual(-2500.0, n["b"].Number, 1e-9); Assert.IsFalse(n["b"].IsInteger);
            Assert.AreEqual("s", n.GetString("c"));
            Assert.IsTrue(n.GetBool("d")); Assert.IsFalse(n.GetBool("e"));
            Assert.IsTrue(n["f"].IsNull);
            Assert.IsTrue(n["g"].IsArray); Assert.AreEqual(3, n["g"].Count); Assert.AreEqual(3, n["g"][2].AsInt());
            Assert.AreEqual("y", n["h"].GetString("x"));
            Assert.IsNull(n["missing"]); Assert.IsNull(n["g"][7]); Assert.IsNull(n["g"].Get("key"));
        }

        [Test]
        public void Parse_StringEscapes_AndUnicode()
        {
            var n = JsonParser.Parse("[\"a\\\"b\", \"line\\nbreak\", \"tab\\t\", \"\\u00e9\\u4e2d\", \"slash\\/\", \"back\\\\slash\"]");
            Assert.AreEqual("a\"b", n[0].String);
            Assert.AreEqual("line\nbreak", n[1].String);
            Assert.AreEqual("tab\t", n[2].String);
            Assert.AreEqual("é中", n[3].String);
            Assert.AreEqual("slash/", n[4].String);
            Assert.AreEqual("back\\slash", n[5].String);
        }

        [Test]
        public void Parse_Whitespace_Bom_Empty_Nested()
        {
            Assert.AreEqual(0, JsonParser.Parse("  \n {  } \r\n").Count);
            Assert.AreEqual(0, JsonParser.Parse("[ ]").Count);
            Assert.AreEqual(5, JsonParser.Parse("\uFEFF5").AsInt());
            var deep = JsonParser.Parse("[[[[[[[[[[1]]]]]]]]]]");
            Assert.AreEqual(1, deep[0][0][0][0][0][0][0][0][0][0].AsInt());
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("{")]
        [TestCase("}")]
        [TestCase("{\"a\":}")]
        [TestCase("{\"a\" 1}")]
        [TestCase("{a: 1}")]
        [TestCase("[1,]")]
        [TestCase("{\"a\":1,}")]
        [TestCase("[1 2]")]
        [TestCase("\"unterminated")]
        [TestCase("\"bad\\escape\"")]
        [TestCase("\"\\u12\"")]
        [TestCase("tru")]
        [TestCase("nul")]
        [TestCase("-")]
        [TestCase("1.")]
        [TestCase("1e")]
        [TestCase("01x")]
        [TestCase("{} extra")]
        [TestCase("\"ctrl\u0001\"", TestName = "Parse_RejectsMalformedText_RawControlCharacter")]
        [TestCase("NaN")]
        public void Parse_RejectsMalformedText_WithTypedException(string text)
        {
            var ex = Assert.Throws<JsonParseException>(() => JsonParser.Parse(text));
            Assert.GreaterOrEqual(ex.Position, 0);
            Assert.IsFalse(JsonParser.TryParse(text, out var node));
            Assert.IsNull(node);
        }

        [Test]
        public void Parse_NullText_Throws_AndDepthIsLimited()
        {
            Assert.Throws<JsonParseException>(() => JsonParser.Parse(null));
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 100; i++) sb.Append('[');
            for (int i = 0; i < 100; i++) sb.Append(']');
            Assert.Throws<JsonParseException>(() => JsonParser.Parse(sb.ToString()));
        }

        [Test]
        public void Numbers_LongsAreExact_FloatsRoundTrip()
        {
            long big = 9007199254740993L; // 2^53 + 1, not representable as double
            var n = JsonParser.Parse(big.ToString(CultureInfo.InvariantCulture));
            Assert.AreEqual(big, n.AsLong());
            Assert.AreEqual(long.MaxValue, JsonParser.Parse(long.MaxValue.ToString(CultureInfo.InvariantCulture)).AsLong());
            Assert.AreEqual(int.MaxValue, JsonParser.Parse("99999999999").AsInt(), "int accessor saturates");
            float[] floats = { 0.1f, 1f / 3f, 143200.5f, -0.000123f, 3.4e38f, 1e-30f, 0f, -0f, 83.72f };
            foreach (var f in floats)
            {
                string text = JsonWriter.Write(JsonNode.Of(f), false);
                Assert.AreEqual(f, JsonParser.Parse(text).AsFloat(), 0f, "float " + f + " via " + text);
            }
            Assert.AreEqual("0.1", JsonWriter.Write(JsonNode.Of(0.1f), false), "shortest round-trip text");
            Assert.AreEqual("12", JsonWriter.Write(JsonNode.Of(12f), false), "integral floats are written as integers");
        }

        [Test]
        public void Writer_EscapesStrings_PrettyAndCompact()
        {
            var o = JsonNode.NewObject().Set("s", "q\"b\\n\n\t\u0001").Set("i", 7).Set("b", true).Set("n", JsonNode.Null()).Set("arr", JsonNode.NewArray().Add("x").Add(1.5f));
            string compact = JsonWriter.Write(o, false);
            Assert.AreEqual("{\"s\":\"q\\\"b\\\\n\\n\\t\\u0001\",\"i\":7,\"b\":true,\"n\":null,\"arr\":[\"x\",1.5]}", compact);
            string pretty = JsonWriter.Write(o, true);
            StringAssert.Contains("\n  \"i\": 7", pretty);
            Assert.AreEqual(compact, JsonWriter.Write(JsonParser.Parse(pretty), false), "pretty output parses back to the same tree");
            Assert.AreEqual("{}", JsonWriter.Write(JsonNode.NewObject(), true).Trim());
            Assert.AreEqual("[]", JsonWriter.Write(JsonNode.NewArray(), false));
            Assert.AreEqual("null", JsonWriter.Write(null, false));
        }

        [Test]
        public void Node_SetReplacesExistingKey_AndTypedAccessorsAreTolerant()
        {
            var o = JsonNode.NewObject().Set("k", 1).Set("k", "two");
            Assert.AreEqual(1, o.Count);
            Assert.AreEqual("two", o.GetString("k"));
            Assert.AreEqual(9, o.GetInt("k", 9), "non-numeric string falls back to the default");
            Assert.AreEqual(5, JsonNode.Of("5").AsInt());
            Assert.AreEqual(2.5f, JsonNode.Of("2.5").AsFloat(), 1e-6f);
            Assert.IsTrue(JsonNode.Of("TRUE").AsBool());
            Assert.IsTrue(JsonNode.Of(3).AsBool());
            Assert.IsFalse(JsonNode.Null().AsBool(false));
            Assert.AreEqual("def", JsonNode.Null().AsString("def"));
            Assert.AreEqual("7", JsonNode.Of(7).AsString());
            Assert.AreEqual(1, JsonNode.Of(true).AsLong());
            Assert.AreEqual(3, JsonNode.Of(2.6).AsLong(), "fractional numbers round");
            Assert.AreEqual(2.6, JsonNode.Of(2.6).AsDouble(), 1e-12);
            Assert.AreEqual("b", JsonNode.NewObject().Set("b", "b").GetAny("a", "b").AsString());
            Assert.Throws<System.InvalidOperationException>(() => JsonNode.Of(1).Set("x", 1));
            Assert.Throws<System.InvalidOperationException>(() => JsonNode.Of(1).Add(JsonNode.Null()));
        }

        [Test]
        public void Writer_IsCultureInvariant()
        {
            var original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Thread.CurrentThread.CurrentUICulture = new CultureInfo("de-DE");
                Assert.AreEqual("1.5", JsonWriter.Write(JsonNode.Of(1.5f), false));
                Assert.AreEqual("-1234567", JsonWriter.Write(JsonNode.Of(-1234567L), false));
                Assert.AreEqual(1.5f, JsonParser.Parse("1.5").AsFloat(), 0f);
                Assert.AreEqual(2.5f, JsonNode.Of("2.5").AsFloat(), 0f);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
                Thread.CurrentThread.CurrentUICulture = original;
            }
        }

        [Test]
        public void RoundTrip_ThousandsOfRandomTrees_AreStable()
        {
            var rng = new System.Random(1234);
            for (int i = 0; i < 2000; i++)
            {
                var tree = RandomTree(rng, 0);
                string a = JsonWriter.Write(tree, (i & 1) == 0);
                var parsed = JsonParser.Parse(a);
                string b = JsonWriter.Write(parsed, (i & 1) == 0);
                Assert.AreEqual(a, b, "iteration " + i);
            }
        }

        static JsonNode RandomTree(System.Random rng, int depth)
        {
            int kind = rng.Next(depth > 3 ? 5 : 7);
            switch (kind)
            {
                case 0: return JsonNode.Null();
                case 1: return JsonNode.Of(rng.Next(2) == 0);
                case 2: return JsonNode.Of((long)rng.Next(int.MinValue, int.MaxValue) * rng.Next(1, 1000));
                case 3: return JsonNode.Of((float)(rng.NextDouble() * 2000.0 - 1000.0));
                case 4:
                    var chars = new char[rng.Next(0, 12)];
                    for (int c = 0; c < chars.Length; c++) chars[c] = (char)rng.Next(1, 0x3000);
                    return JsonNode.Of(new string(chars));
                case 5:
                    var arr = JsonNode.NewArray();
                    int n = rng.Next(0, 5);
                    for (int k = 0; k < n; k++) arr.Add(RandomTree(rng, depth + 1));
                    return arr;
                default:
                    var obj = JsonNode.NewObject();
                    int m = rng.Next(0, 5);
                    for (int k = 0; k < m; k++) obj.Set("k" + k + (char)rng.Next(0x20, 0x7f), RandomTree(rng, depth + 1));
                    return obj;
            }
        }

        [Test]
        public void NumericAccessors_NeverReturnNaNInfinityOrAWrappedLong()
        {
            Assert.AreEqual(0.5f, JsonNode.Of("NaN").AsFloat(0.5f));
            Assert.AreEqual(0.5f, JsonNode.Of("Infinity").AsFloat(0.5f));
            Assert.AreEqual(0.5f, JsonParser.Parse("1e39").AsFloat(0.5f), "beyond the float range");
            Assert.AreEqual(0.5f, JsonParser.Parse("-1e39").AsFloat(0.5f));
            Assert.AreEqual(long.MaxValue, JsonParser.Parse("1e30").AsLong());
            Assert.AreEqual(long.MinValue, JsonParser.Parse("-1e30").AsLong());
            Assert.AreEqual(long.MaxValue, JsonParser.Parse("99999999999999999999").AsLong());
            Assert.AreEqual(int.MaxValue, JsonParser.Parse("1e30").AsInt());
            Assert.AreEqual(1500, JsonParser.Parse("1.5e3").AsLong());
            Assert.AreEqual(7, JsonNode.Of(double.NaN).AsLong(7));
        }
    }
}
