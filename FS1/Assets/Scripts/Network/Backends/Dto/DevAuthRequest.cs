namespace FS1.Network.Backends
{
    /// <summary>
    /// Authentication request for the development login flow using an explicit
    /// account/password pair.
    /// </summary>
    /// <param name="Account">The developer account identifier.</param>
    /// <param name="Password">The plaintext password for the dev account.</param>
    /// <remarks>
    /// Positional record: this is a simple immutable value carrier, so the
    /// positional form gives value equality and a concise constructor for free.
    /// Lives in the Dto/ subfolder but keeps the <c>FS1.Network.Backends</c>
    /// namespace so consumers need no extra using to reach it.
    /// </remarks>
    public sealed record DevAuthRequest(string Account, string Password) : IAuthRequest;
}
