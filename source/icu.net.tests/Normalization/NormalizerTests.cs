// Copyright (c) 2013-2026 SIL Global
// This software is licensed under the MIT license (http://opensource.org/licenses/MIT)
using System;
using System.Text;
using Icu.Normalization;
using NUnit.Framework;

namespace Icu.Tests
{
	[TestFixture]
	public class NormalizerTests
	{
		[TestCase("XA\u0308bc", Normalizer.UNormalizationMode.UNORM_NFC, ExpectedResult = "X\u00C4bc")]
		[TestCase("X\u00C4bc", Normalizer.UNormalizationMode.UNORM_NFD, ExpectedResult = "XA\u0308bc")]
		[TestCase("tést", Normalizer.UNormalizationMode.UNORM_NFD, ExpectedResult = "te\u0301st")]
		[TestCase("te\u0301st", Normalizer.UNormalizationMode.UNORM_NFC, ExpectedResult = "tést")]
		[TestCase("te\u0301st", Normalizer.UNormalizationMode.UNORM_NFD, ExpectedResult = "te\u0301st")]
		[TestCase("①Ä", Normalizer.UNormalizationMode.UNORM_NFKC, ExpectedResult = "1Ä")]
		[TestCase("①Ä", Normalizer.UNormalizationMode.UNORM_NFKD, ExpectedResult = "1A\u0308")]
		// FCD preserves precomposed characters unless the combining marks need reordering.
		[TestCase("Ä", Normalizer.UNormalizationMode.UNORM_FCD, ExpectedResult = "Ä")]
		[TestCase("Ä\u0323", Normalizer.UNormalizationMode.UNORM_FCD,
			ExpectedResult = "A\u0323\u0308")]
		[TestCase("Ä\u0323", Normalizer.UNormalizationMode.UNORM_NONE,
			ExpectedResult = "Ä\u0323")]
		[TestCase(null, Normalizer.UNormalizationMode.UNORM_NONE, ExpectedResult = "")]
		public string Normalize(string src, Normalizer.UNormalizationMode mode)
		{
			return Normalizer.Normalize(src, mode);
		}

		[TestCase("X\u00C4bc", Normalizer.UNormalizationMode.UNORM_NFC, ExpectedResult = true)]
		[TestCase("XA\u0308bc", Normalizer.UNormalizationMode.UNORM_NFC, ExpectedResult = false)]
		[TestCase("X\u00C4bc", Normalizer.UNormalizationMode.UNORM_NFD, ExpectedResult = false)]
		[TestCase("XA\u0308bc", Normalizer.UNormalizationMode.UNORM_NFD, ExpectedResult = true)]
		[TestCase("Ä", Normalizer.UNormalizationMode.UNORM_FCD, ExpectedResult = true)]
		[TestCase("Ä\u0323", Normalizer.UNormalizationMode.UNORM_FCD, ExpectedResult = false)]
		[TestCase("Ä\u0323", Normalizer.UNormalizationMode.UNORM_NONE, ExpectedResult = true)]
		[TestCase(null, Normalizer.UNormalizationMode.UNORM_NONE, ExpectedResult = true)]
		public bool IsNormalized(string src, Normalizer.UNormalizationMode expectNormalizationMode)
		{
			return Normalizer.IsNormalized(src, expectNormalizationMode);
		}

		// https://github.com/sillsdev/icu-dotnet/issues/47
		[TestCase("⒆⑵Ⓖ⒭⓫⒄⒱ⓞ")]
		[TestCase("㎞㌻㌵㍑㍑")]
		[TestCase("㌎㍊㌵㌇㌿")]
		public void Normalize_NoOverflowError(string input)
		{
			Assert.That(() => Normalizer.Normalize(input, Normalizer.UNormalizationMode.UNORM_NFKC),
				Throws.Nothing);
		}
	}
}
