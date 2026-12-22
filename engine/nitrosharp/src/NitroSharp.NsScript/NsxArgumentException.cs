using System;

namespace NitroSharp.NsScript
{
    /// <summary>
    /// Raised while converting the arguments of a built-in function call when the
    /// supplied values do not fit the expected parameter.
    /// This is a script problem, not an engine defect: the VM reports it and resumes
    /// with the next instruction instead of tearing down the game loop.
    /// </summary>
    public sealed class NsxArgumentException : Exception
    {
        public NsxArgumentException(string message) : base(message)
        {
        }
    }
}
