using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>
/// TC.HS.29 (FR.32.14): the host's exit event can be set by every process of the user, a normal one included when the host runs elevated. The event is
/// created with a descriptor that grants the user wait and set, and a Medium no-write-up mandatory label; the descriptor is read back from the real event.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class UserSignalledEventTests
{
	private const int KernelObject = 6;               // SE_KERNEL_OBJECT
	private const uint DaclInformation = 0x00000004;  // DACL_SECURITY_INFORMATION
	private const uint LabelInformation = 0x00000010; // LABEL_SECURITY_INFORMATION
	private const int WaitAndSet = 0x00100002;        // SYNCHRONIZE | EVENT_MODIFY_STATE
	private const byte MandatoryLabelAceType = 0x11;  // SYSTEM_MANDATORY_LABEL_ACE_TYPE
	private const uint NoWriteUp = 0x1;               // SYSTEM_MANDATORY_LABEL_NO_WRITE_UP
	private const string MediumLabelSid = "S-1-16-8192";

	private static string NewName() => @"Local\TessynTest.UserSignalledEvent." + Guid.NewGuid().ToString("N");

	[Fact]
	public void TheDescriptor_GrantsTheUserWaitAndSet_AndLabelsTheEventMedium()
	{
		var sddl = new UserSignalledEvent().SecurityDescriptorFor("S-1-5-21-1-2-3-1001");

		Assert.Contains("(A;;0x00100002;;;S-1-5-21-1-2-3-1001)", sddl);
		Assert.Contains("(A;;GA;;;SY)", sddl);
		Assert.EndsWith("S:(ML;;NW;;;ME)", sddl);
	}

	[Fact]
	public void TheRealEvent_CarriesTheUserAceAndTheMediumLabel()
	{
		using var handle = new UserSignalledEvent().Create(NewName());

		var descriptor = ReadDescriptor(handle);

		// Structural, not SDDL text: SDDL abbreviates well-known SIDs (the built-in Administrator, RID 500, is written "LA"), so a text search for the
		// user's SID string fails when the user is that account (the GitHub windows-latest runner).
		var user = WindowsIdentity.GetCurrent().User!;
		Assert.Contains(descriptor.DiscretionaryAcl!.Cast<GenericAce>(),
			ace => ace is CommonAce common && common.AceQualifier == AceQualifier.AccessAllowed && common.SecurityIdentifier == user && common.AccessMask == WaitAndSet);
		Assert.Contains(descriptor.SystemAcl!.Cast<GenericAce>(), ace => IsMediumNoWriteUpLabel(BinaryFormOf(ace)));
	}

	[Fact]
	public void AClientThatOpensTheEventByName_CanSetIt_AndTheWaitWakes()
	{
		var name = NewName();
		using var handle = new UserSignalledEvent().Create(name);

		using (var client = EventWaitHandle.OpenExisting(name))
			Assert.True(client.Set());

		Assert.True(handle.WaitOne(TimeSpan.FromSeconds(5)));
		Assert.False(handle.WaitOne(0));   // auto-reset: one signal, one wake
	}

	[Fact]
	public void TheHostExitListener_UsesIt_SoASignalByNameRunsTheRequest()
	{
		var name = NewName();
		using var listener = new DaemonHostExitListener(name);
		using var requested = new ManualResetEventSlim();
		listener.Start(requested.Set);

		Assert.True(DaemonHostExitListener.IsListening(name));
		Assert.True(DaemonHostExitListener.Signal(name));
		Assert.True(requested.Wait(TimeSpan.FromSeconds(5)));
	}

	private static byte[] BinaryFormOf(GenericAce ace)
	{
		var bytes = new byte[ace.BinaryLength];
		ace.GetBinaryForm(bytes, 0);
		return bytes;
	}

	/// <summary>A mandatory-label ACE (type 0x11) is binary: type, flags, size (4 bytes), mask (4), then the label SID. Medium is S-1-16-8192, no-write-up is mask 1.</summary>
	private static bool IsMediumNoWriteUpLabel(byte[] ace)
		=> ace[0] == MandatoryLabelAceType
			&& BitConverter.ToUInt32(ace, 4) == NoWriteUp
			&& new SecurityIdentifier(ace, 8) == new SecurityIdentifier(MediumLabelSid);

	private static RawSecurityDescriptor ReadDescriptor(WaitHandle handle)
	{
		var error = GetSecurityInfo(handle.SafeWaitHandle.DangerousGetHandle(), KernelObject, DaclInformation | LabelInformation,
			out _, out _, out _, out _, out var descriptor);
		Assert.Equal(0, error);
		try
		{
			var bytes = new byte[GetSecurityDescriptorLength(descriptor)];
			Marshal.Copy(descriptor, bytes, 0, bytes.Length);
			return new RawSecurityDescriptor(bytes, 0);
		}
		finally
		{
			LocalFree(descriptor);
		}
	}

	[DllImport("advapi32.dll", SetLastError = true)]
	private static extern int GetSecurityInfo(IntPtr handle, int objectType, uint securityInfo, out IntPtr owner, out IntPtr group, out IntPtr dacl, out IntPtr sacl, out IntPtr securityDescriptor);

	[DllImport("advapi32.dll")]
	private static extern uint GetSecurityDescriptorLength(IntPtr securityDescriptor);

	[DllImport("kernel32.dll")]
	private static extern IntPtr LocalFree(IntPtr memory);
}
