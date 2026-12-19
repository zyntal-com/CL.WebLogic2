using CodeLogic.Core.Events;

namespace CL.WebLogic.Cms.Events;

/// <summary>An entry was saved, published, unpublished, renamed or deleted (<paramref name="Change"/>).</summary>
public sealed record WebCmsEntryChangedEvent(string TenantId, string EntryId, string Type, string Slug, string Change) : IEvent;
