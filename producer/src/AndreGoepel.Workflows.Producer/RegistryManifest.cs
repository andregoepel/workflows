namespace AndreGoepel.Workflows.Producer;

internal sealed record RegistryManifest(string Digest, string MediaType, byte[] Body);
