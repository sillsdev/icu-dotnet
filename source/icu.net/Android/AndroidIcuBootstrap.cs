// Copyright (c) 2013-2026 SIL Global
// This software is licensed under the MIT license (http://opensource.org/licenses/MIT)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using Android.Content;
using Dalvik.SystemInterop;

namespace Icu
{
	internal static class AndroidIcuBootstrap
	{
		private const int RTLD_NOW = 2;
		private const int RTLD_GLOBAL = 0x00100;
		private const int RTLD_NOLOAD = 0x4;
		private static readonly object DataSetupLock = new();
		// JavaSystem.LoadLibrary succeeds without a real dlopen handle; NativeMethods.AndroidDlsym recognizes this sentinel.
		private static readonly IntPtr JavaLoadedLibrary = (IntPtr)1;
		private static int _icuMajorVersion;
		private static bool _configured;

		internal static void EnsureConfigured()
		{
			if (_configured)
				return;

			var context = Android.App.Application.Context;
			var nativeDir = context?.ApplicationInfo?.NativeLibraryDir;
			if (string.IsNullOrEmpty(nativeDir) || context == null)
				return;

			_icuMajorVersion = DetectBundledIcuMajorVersion(context);
			NativeMethods.PreferredDirectory = nativeDir;
			NativeMethods.AndroidBundledIcuMajorVersion = _icuMajorVersion;
			NativeMethods.AndroidLoadNativeLibrary = LoadBundledNativeLibrary;
			EnsureIcuDataFile(context);
			Wrapper.DataDirectory = GetIcuDataDirectory(context);
			_configured = true;
		}

		private static string GetIcuDataDirectory(Context context) =>
			Path.Combine(context.FilesDir!.AbsolutePath, "icu");

		/// <summary>
		/// Discover the bundled ICU major version from <c>icudtNl.dat</c> in app assets,
		/// honoring <see cref="Wrapper.ConfineIcuVersions"/> when the app called it first.
		/// </summary>
		private static int DetectBundledIcuMajorVersion(Context context)
		{
			var found = new HashSet<int>();

			try
			{
				var listed = context.Assets?.List(string.Empty);
				if (listed != null)
				{
					foreach (var name in listed)
						TryAddIcuDataVersion(name, found);
				}
			}
			catch (IOException)
			{
			}

			if (found.Count == 0)
				AddIcuVersionsFromApkAssets(found);

			if (found.Count == 0)
			{
				for (var version = NativeMethods.MaxIcuVersion; version >= NativeMethods.MinIcuVersion; version--)
				{
					if (AssetExists(context, $"icudt{version}l.dat"))
						found.Add(version);
				}
			}

			if (found.Count == 0)
			{
				throw new InvalidOperationException(
					"No ICU data file (icudtNl.dat) was found in the Android app assets within " +
					$"versions {NativeMethods.MinIcuVersion}-{NativeMethods.MaxIcuVersion}. " +
					"Reference a native package such as Icu4c.Android.Fw.Lib, or call " +
					$"{nameof(Wrapper)}.{nameof(Wrapper.ConfineIcuVersions)} before " +
					$"{nameof(Wrapper)}.{nameof(Wrapper.Init)} to select a bundled version.");
			}

			return found.Max();
		}

		private static void TryAddIcuDataVersion(string fileName, HashSet<int> found)
		{
			if (!NativeMethods.TryParseIcuDataFileName(fileName, out var major))
				return;
			if (major >= NativeMethods.MinIcuVersion && major <= NativeMethods.MaxIcuVersion)
				found.Add(major);
		}

		private static void AddIcuVersionsFromApkAssets(HashSet<int> found)
		{
			foreach (var apkPath in GetApkPaths())
			{
				if (string.IsNullOrEmpty(apkPath) || !File.Exists(apkPath))
					continue;

				try
				{
					using var zip = ZipFile.OpenRead(apkPath);
					foreach (var entry in zip.Entries)
					{
						var name = entry.FullName.Replace('\\', '/');
						if (name.IndexOf("assets/", StringComparison.OrdinalIgnoreCase) < 0)
							continue;
						TryAddIcuDataVersion(Path.GetFileName(name), found);
					}
				}
				catch (InvalidDataException)
				{
				}
				catch (IOException)
				{
				}
			}
		}

		private static bool AssetExists(Context context, string name)
		{
			try
			{
				using var stream = context.Assets!.Open(name);
				return stream != null;
			}
			catch (Java.IO.FileNotFoundException)
			{
				return false;
			}
			catch (IOException)
			{
				return false;
			}
		}

		private static void EnsureIcuDataFile(Context context)
		{
			var datName = $"icudt{_icuMajorVersion}l.dat";
			var dataDir = GetIcuDataDirectory(context);

			lock (DataSetupLock)
			{
				Directory.CreateDirectory(dataDir);
				var datPath = Path.Combine(dataDir, datName);
				if (!File.Exists(datPath))
				{
					var tempPath = datPath + ".tmp";
					using (var input = context.Assets!.Open(datName))
					using (var output = File.Create(tempPath))
						input.CopyTo(output);
					File.Move(tempPath, datPath, overwrite: true);
				}
			}
		}

		private static IntPtr LoadBundledNativeLibrary(string libraryFileName)
		{
			var path = FindInstalledLibrary(libraryFileName);
			if (path != null)
			{
				// Prefer NativeLibrary.Load so NativeLibrary.TryGetExport can resolve symbols.
				try
				{
					var handle = NativeLibrary.Load(path);
					if (handle != IntPtr.Zero)
						return handle;
				}
				catch (DllNotFoundException)
				{
				}

				var dlopenHandle = Dlopen(path, RTLD_NOW | RTLD_GLOBAL);
				if (dlopenHandle != IntPtr.Zero)
					return dlopenHandle;
			}

			// Last resort when dlopen/NativeLibrary cannot open the .so directly.
			return TryLoadWithJavaLibrary(libraryFileName);
		}

		// The class loader does the lookup System.loadLibrary uses, so it knows whether the libraries were
		// extracted at install or stay inside an APK split (apk!/lib/<abi>/...), and which ABI applies.
		private static string? FindInstalledLibrary(string libraryFileName)
		{
			if (Android.App.Application.Context?.ClassLoader is not BaseDexClassLoader loader)
				return null;

			foreach (var fileName in GetLibraryFileNameVariants(libraryFileName))
			{
				if (!fileName.StartsWith("lib", StringComparison.Ordinal) ||
				    !fileName.EndsWith(".so", StringComparison.Ordinal))
					continue;

				var path = loader.FindLibrary(fileName[3..^3]);
				if (!string.IsNullOrEmpty(path))
					return path;
			}

			return null;
		}

		private static IEnumerable<string> GetLibraryFileNameVariants(string libraryFileName)
		{
			yield return libraryFileName;

			// APK libs are renamed to libicu*.so but ELF NEEDED entries use libicu*.so.N.
			if (_icuMajorVersion > 0 &&
			    libraryFileName.EndsWith($".so.{_icuMajorVersion}", StringComparison.Ordinal))
			{
				var unversioned = libraryFileName[..^($".{_icuMajorVersion}".Length)];
				if (!string.Equals(unversioned, libraryFileName, StringComparison.Ordinal))
					yield return unversioned;
			}
			else if (_icuMajorVersion > 0 &&
			         libraryFileName.EndsWith(".so", StringComparison.Ordinal) &&
			         libraryFileName.StartsWith("libicu", StringComparison.Ordinal))
			{
				yield return $"{libraryFileName}.{_icuMajorVersion}";
			}
		}

		private static IEnumerable<string> GetApkPaths()
		{
			var appInfo = Android.App.Application.Context?.ApplicationInfo;
			if (appInfo == null)
				yield break;

			if (appInfo.SplitSourceDirs != null)
			{
				foreach (var split in appInfo.SplitSourceDirs)
					yield return split;
			}

			if (!string.IsNullOrEmpty(appInfo.SourceDir))
				yield return appInfo.SourceDir;
		}

		private static IntPtr TryLoadWithJavaLibrary(string libraryFileName)
		{
			if (!libraryFileName.StartsWith("lib", StringComparison.Ordinal) ||
			    !libraryFileName.EndsWith(".so", StringComparison.Ordinal))
				return IntPtr.Zero;

			var shortName = libraryFileName.Substring(3, libraryFileName.Length - 6);
			try
			{
				Java.Lang.JavaSystem.LoadLibrary(shortName);
			}
			catch (Java.Lang.UnsatisfiedLinkError)
			{
				return IntPtr.Zero;
			}

			// Prefer a real linker handle so dlsym/NativeLibrary.TryGetExport can resolve ICU symbols.
			// System.loadLibrary alone is not visible to RTLD_DEFAULT under Android linker namespaces.
			foreach (var fileName in GetLibraryFileNameVariants(libraryFileName))
			{
				var handle = Dlopen(fileName, RTLD_NOW | RTLD_NOLOAD | RTLD_GLOBAL);
				if (handle != IntPtr.Zero)
					return handle;
			}

			return JavaLoadedLibrary;
		}

		// dlopen lives in libdl on modern Android; keep libc paths as a fallback.
		private static readonly string SystemLibdlPath = File.Exists("/system/lib64/libdl.so")
			? "/system/lib64/libdl.so"
			: File.Exists("/system/lib/libdl.so")
				? "/system/lib/libdl.so"
				: File.Exists("/system/lib64/libc.so")
					? "/system/lib64/libc.so"
					: "/system/lib/libc.so";

		[DllImport("/system/lib64/libdl.so", EntryPoint = "dlopen", BestFitMapping = false)]
		private static extern IntPtr SystemLib64LibdlDlopen(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string file, int mode);

		[DllImport("/system/lib/libdl.so", EntryPoint = "dlopen", BestFitMapping = false)]
		private static extern IntPtr SystemLibLibdlDlopen(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string file, int mode);

		[DllImport("/system/lib64/libc.so", EntryPoint = "dlopen", BestFitMapping = false)]
		private static extern IntPtr SystemLib64Dlopen(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string file, int mode);

		[DllImport("/system/lib/libc.so", EntryPoint = "dlopen", BestFitMapping = false)]
		private static extern IntPtr SystemLibDlopen(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string file, int mode);

		private static IntPtr Dlopen(string path, int mode)
		{
			try
			{
				if (SystemLibdlPath.Contains("lib64", StringComparison.Ordinal) &&
				    SystemLibdlPath.Contains("libdl", StringComparison.Ordinal))
					return SystemLib64LibdlDlopen(path, mode);
				if (SystemLibdlPath.Contains("libdl", StringComparison.Ordinal))
					return SystemLibLibdlDlopen(path, mode);
				return SystemLibdlPath.Contains("lib64", StringComparison.Ordinal)
					? SystemLib64Dlopen(path, mode)
					: SystemLibDlopen(path, mode);
			}
			catch (DllNotFoundException)
			{
				return IntPtr.Zero;
			}
			catch (EntryPointNotFoundException)
			{
				return IntPtr.Zero;
			}
		}
	}
}
