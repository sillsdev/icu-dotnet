// Copyright (c) 2026 SIL Global
// This software is licensed under the MIT license (http://opensource.org/licenses/MIT)
using NUnit.Framework;

namespace Icu.Tests
{
	[TestFixture]
	public class AndroidAbiTests
	{
		[TestCase("/data/app/com.example-1/lib/arm64", "arm64-v8a")]
		[TestCase("/data/app/com.example-1/lib/arm", "armeabi-v7a")]
		[TestCase("/data/app/com.example-1/lib/x86_64", "x86_64")]
		[TestCase("/data/app/com.example-1/lib/x86", "x86")]
		[TestCase("/data/app/com.example-1/lib/riscv64", "riscv64")]
		[TestCase("/data/app/com.example-1/lib/arm64/", "arm64-v8a")]
		public void GetAndroidAbiFolder_MapsToApkFolder(string nativeLibraryDir, string expected)
		{
			Assert.That(NativeMethods.GetAndroidAbiFolder(nativeLibraryDir), Is.EqualTo(expected));
		}

		[TestCase(null)]
		[TestCase("")]
		public void GetAndroidAbiFolder_ReturnsNullWithoutDir(string nativeLibraryDir)
		{
			Assert.That(NativeMethods.GetAndroidAbiFolder(nativeLibraryDir), Is.Null);
		}

		[TestCase("/data/app/x/split_config.arm64_v8a.apk", "arm64-v8a")]
		[TestCase("/data/app/x/split_feature1.config.arm64_v8a.apk", "arm64-v8a")]
		[TestCase("/data/app/x/split_config.armeabi_v7a.apk", "armeabi-v7a")]
		[TestCase("/data/app/x/split_config.x86_64.apk", "x86_64")]
		[TestCase("/data/app/x/split_config.x86.apk", "x86")]
		public void IsAndroidSplitApkForAbi_MatchesSplitForAbi(string apkPath, string abi)
		{
			Assert.That(NativeMethods.IsAndroidSplitApkForAbi(apkPath, abi), Is.True);
		}

		[TestCase("/data/app/x/split_config.x86_64.apk", "x86")]
		[TestCase("/data/app/com.acme.x86tools-abc/split_config.en.apk", "x86")]
		[TestCase("/data/app/x/split_config.arm64_v8a.apk", "armeabi-v7a")]
		[TestCase("/data/app/x/base.apk", "arm64-v8a")]
		[TestCase(null, "arm64-v8a")]
		[TestCase("", "arm64-v8a")]
		[TestCase("/data/app/x/split_config.arm64_v8a.apk", null)]
		[TestCase("/data/app/x/split_config.arm64_v8a.apk", "")]
		public void IsAndroidSplitApkForAbi_RejectsOtherApks(string apkPath, string abi)
		{
			Assert.That(NativeMethods.IsAndroidSplitApkForAbi(apkPath, abi), Is.False);
		}
	}
}
