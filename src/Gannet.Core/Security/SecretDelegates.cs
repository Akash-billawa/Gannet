namespace Gannet.Core.Security;

// Custom delegates are required because ReadOnlySpan<T> is a ref struct and
// cannot be a generic type argument to Func<>/Action<> in C# 12.

public delegate TResult SecretReader<out TResult>(ReadOnlySpan<byte> secret);
public delegate void SecretAction(ReadOnlySpan<byte> secret);
public delegate TResult VaultSecretConsumer<out TResult>(CredentialMetadata metadata, ReadOnlySpan<byte> secret);
public delegate void OriginHeaderAction(ReadOnlySpan<byte> cookie, ReadOnlySpan<byte> authorization);
public delegate void ProxyAuthAction(ReadOnlySpan<byte> proxyAuthorization);
