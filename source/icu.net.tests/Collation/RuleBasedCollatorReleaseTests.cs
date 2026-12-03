// Copyright (c) 2026 SIL Global
// This software is licensed under the MIT license (http://opensource.org/licenses/MIT)
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Icu.Collation;
using NUnit.Framework;

namespace Icu.Tests.Collation
{
	/// <summary>
	/// Checks that the native ICU collator is closed (ucol_close) when a RuleBasedCollator is released.
	/// These tests record the handles passed to NativeMethods.ucol_close, then forward to ICU.
	/// </summary>
	[TestFixture]
	[NonParallelizable]
	public class RuleBasedCollatorReleaseTests
	{
		private FieldInfo _closeField;
		private object _methodsContainer;
		private Delegate _originalClose;
		private CloseRecorder _recorder;

		private sealed class CloseRecorder
		{
			private readonly Delegate _inner;
			private readonly object _lock = new object();
			private readonly HashSet<IntPtr> _closed = new HashSet<IntPtr>();
			private readonly int _ownerThread = Environment.CurrentManagedThreadId;

			public CloseRecorder(Delegate inner) => _inner = inner;

			public void Close(IntPtr coll)
			{
				lock (_lock)
				{
					_closed.Add(coll);
					if (coll != IntPtr.Zero && Environment.CurrentManagedThreadId == _ownerThread)
						Count++;
				}
				_inner.DynamicInvoke(coll);
			}

			/// <summary>
			/// Closes made on the thread that created the recorder (the test thread). Closes on the
			/// finalizer thread are left out: a collator leaked by an earlier test can be finalized
			/// at any time.
			/// </summary>
			public int Count { get; private set; }

			public bool WasClosed(IntPtr coll)
			{
				lock (_lock)
					return _closed.Contains(coll);
			}
		}

		[SetUp]
		public void Setup()
		{
			// ucol_close(NULL) is a no-op in ICU; calling it makes NativeMethods bind the real function
			NativeMethods.ucol_close(IntPtr.Zero);
			var containerField = typeof(NativeMethods).GetField("CollatorMethods", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(containerField, Is.Not.Null);
			_methodsContainer = containerField.GetValue(null);
			_closeField = _methodsContainer.GetType().GetField("ucol_close", BindingFlags.NonPublic | BindingFlags.Instance);
			Assert.That(_closeField, Is.Not.Null);
			_originalClose = (Delegate)_closeField.GetValue(_methodsContainer);
			Assert.That(_originalClose, Is.Not.Null);
			_recorder = new CloseRecorder(_originalClose);
			_closeField.SetValue(_methodsContainer,
				Delegate.CreateDelegate(_closeField.FieldType, _recorder, nameof(CloseRecorder.Close)));
		}

		[TearDown]
		public void TearDown()
		{
			_closeField?.SetValue(_methodsContainer, _originalClose);
		}

		private static IntPtr NativeHandle(RuleBasedCollator collator)
		{
			var handleField = typeof(RuleBasedCollator).GetField("_collatorHandle", BindingFlags.NonPublic | BindingFlags.Instance);
			Assert.That(handleField, Is.Not.Null);
			var handle = ((SafeHandle)handleField.GetValue(collator)).DangerousGetHandle();
			Assert.That(handle, Is.Not.EqualTo(IntPtr.Zero));
			return handle;
		}

		[Test]
		public void Dispose_ClosesNativeCollator()
		{
			var collator = new RuleBasedCollator("&b < a");
			var handle = NativeHandle(collator);

			collator.Dispose();

			Assert.That(_recorder.WasClosed(handle), Is.True, "ucol_close was not called for the disposed collator");
		}

		[Test]
		public void Dispose_Twice_DoesNotThrow()
		{
			var collator = new RuleBasedCollator("&b < a");
			NativeHandle(collator);

			collator.Dispose();
			Assert.That(() => collator.Dispose(), Throws.Nothing);
		}

		[Test]
		public void Clone_Dispose_ClosesNativeCollator()
		{
			using (var original = new RuleBasedCollator("&b < a"))
			{
				var clone = (RuleBasedCollator)original.Clone();
				var handle = NativeHandle(clone);

				clone.Dispose();

				Assert.That(_recorder.WasClosed(handle), Is.True, "ucol_close was not called for the disposed clone");
				Assert.That(original.Compare("a", "b"), Is.GreaterThan(0), "disposing the clone must not affect the original");
			}
		}

		[Test]
		public void CreateFromLocale_Dispose_ClosesNativeCollator()
		{
			var collator = (RuleBasedCollator)Collator.Create("en-US");
			var handle = NativeHandle(collator);

			collator.Dispose();

			Assert.That(_recorder.WasClosed(handle), Is.True, "ucol_close was not called for a locale collator");
		}

		[Test]
		public void CheckRules_ClosesTheCollatorItOpens()
		{
			var before = _recorder.Count;

			Assert.That(Collator.CheckRules("&b < a"), Is.Null);

			Assert.That(_recorder.Count, Is.EqualTo(before + 1), "CheckRules must close the collator it opened to check the rules");
		}

		[Test]
		public void GetCollationRules_ClosesTheCollatorItOpens()
		{
			var before = _recorder.Count;

			Collator.GetCollationRules("en-US");

			Assert.That(_recorder.Count, Is.EqualTo(before + 1), "GetCollationRules must close the collator it opened");
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static IntPtr CreateAndDropCollator()
		{
			return NativeHandle(new RuleBasedCollator("&b < a"));
		}

		[Test]
		public void Finalize_ClosesNativeCollator()
		{
			var handle = CreateAndDropCollator();

			for (var i = 0; i < 3 && !_recorder.WasClosed(handle); i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}

			Assert.That(_recorder.WasClosed(handle), Is.True, "ucol_close was not called when the collator was finalized");
		}
	}
}
