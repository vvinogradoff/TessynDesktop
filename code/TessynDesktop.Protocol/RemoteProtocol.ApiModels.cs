namespace TessynDesktop.Models.Remote;

public static partial class RemoteProtocol
{
	/// <summary>
	/// FR.34 (tdcp-spec 10.A15): the API key store and the API model definitions. Every method is loopback only (<c>remoteCallable: false</c>; the relay answers
	/// <c>-32601</c>), announced by the <see cref="Capability"/> flag of the loopback <c>client.hello</c>. <c>apiKeys.set</c> is the only message that carries a key
	/// value; no result, event or error carries one.
	/// </summary>
	public static class ApiModelsApi
	{
		public const string Capability = "apiModels.admin";

		/// <summary><c>apiKeys.list {}</c> answers <c>{ keys: [{ name, usedBy: [model id] }] }</c>. Never a value.</summary>
		public const string KeysListMethod = "apiKeys.list";

		/// <summary><c>apiKeys.set { name, value }</c> creates or replaces a key (write-only) and answers <c>{ name }</c>. An invalid name or value is <c>-32602</c>.</summary>
		public const string KeysSetMethod = "apiKeys.set";

		/// <summary><c>apiKeys.delete { name }</c> deletes a key and answers <c>{ deleted }</c>. Refused with <c>-32602</c> while a model uses it; the message names the models.</summary>
		public const string KeysDeleteMethod = "apiKeys.delete";

		/// <summary><c>apiModels.list {}</c> answers <c>{ models: [ApiModelDto] }</c> in stored order, each with <c>hasKey</c>.</summary>
		public const string ModelsListMethod = "apiModels.list";

		/// <summary><c>apiModels.save { model }</c> creates (no <c>id</c>) or updates one definition and answers it with its <c>id</c>. An invalid member is <c>-32602</c> naming it.</summary>
		public const string ModelsSaveMethod = "apiModels.save";

		/// <summary><c>apiModels.delete { id }</c> deletes a definition and answers <c>{ deleted }</c>.</summary>
		public const string ModelsDeleteMethod = "apiModels.delete";

		/// <summary><c>apiModels.test { model }</c> runs the Test of FR.34.8 on the given, possibly unsaved, fields and answers <c>{ outcome, detail, elapsedMs }</c>.</summary>
		public const string ModelsTestMethod = "apiModels.test";

		/// <summary>Notification <c>{ reason: "models" | "keys" }</c> after every key or model change. Local stream only.</summary>
		public const string ChangedEvent = "apiModels.changed";

		public const string ChangedReasonModels = "models";
		public const string ChangedReasonKeys = "keys";
	}
}
