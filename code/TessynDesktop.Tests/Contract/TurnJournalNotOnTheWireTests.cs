using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using TessynDesktop.Models.Remote;
using Xunit;

namespace TessynDesktop.Tests.Contract;

/// <summary>
/// TC.RCV.09 (FR.36.1): the turn journal is never sent to clients. No TDCP method, event or <c>session.*</c> result carries a journal record or its path:
/// the golden files (the frozen shape of every result and event) never name the journal folder or the record's <c>stoppedBy</c> member, and no public wire type
/// of the protocol assembly has a member that would carry a record.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class TurnJournalNotOnTheWireTests
{
	[Fact]
	public void TC_RCV_09_NoGoldenFileMentionsTheJournalFolderOrStoppedBy()
	{
		var golden = Directory.GetFiles(GoldenFolder(), "*.json", SearchOption.AllDirectories);
		Assert.NotEmpty(golden);

		var offenders = golden
			.Where(file =>
			{
				var text = File.ReadAllText(file);
				return text.Contains(Constants.TurnRecovery.FolderName, StringComparison.OrdinalIgnoreCase)
					|| text.Contains("stoppedBy", StringComparison.OrdinalIgnoreCase)
					|| text.Contains("turn-journal", StringComparison.OrdinalIgnoreCase);
			})
			.Select(Path.GetFileName)
			.ToList();

		Assert.True(offenders.Count == 0, "Golden files that carry the journal: " + string.Join(", ", offenders));
	}

	[Fact]
	public void TC_RCV_09_NoPublicWireTypeCarriesAJournalRecordOrItsMembers()
	{
		var wire = typeof(SessionEntryDto).Assembly;
		var offenders = wire.GetExportedTypes()
			.SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
				.Where(member => member is PropertyInfo or FieldInfo)
				.Select(member => $"{type.Name}.{member.Name}"))
			.Where(name => name.Contains("Journal", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".StoppedBy", StringComparison.OrdinalIgnoreCase))
			.ToList();

		Assert.True(offenders.Count == 0, "Wire members that would carry the journal: " + string.Join(", ", offenders));
	}

	private static string GoldenFolder([CallerFilePath] string thisFile = "") => Path.Combine(Path.GetDirectoryName(thisFile)!, "Golden");
}
