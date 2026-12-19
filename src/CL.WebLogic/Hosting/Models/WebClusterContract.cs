namespace CL.WebLogic.Hosting.Models;

/// <summary>
/// A contract whose state must be shared between nodes, registered by an add-on
/// (<c>services.AddSingleton(new WebClusterContract(typeof(IMyStore), "why"))</c>). The cluster check reports a
/// node-local implementation of it like those of the built-in contracts.
/// </summary>
/// <param name="Contract">The service type.</param>
/// <param name="Why">What goes wrong with a per-node copy.</param>
/// <param name="Required">An error when node-local (false: a warning).</param>
public sealed record WebClusterContract(Type Contract, string Why, bool Required = true);
