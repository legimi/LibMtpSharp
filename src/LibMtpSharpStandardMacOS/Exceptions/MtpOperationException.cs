using System;
using System.Collections.Generic;

namespace LibMtpSharpStandardMacOS.Exceptions
{
    public class MtpOperationException : Exception
    {
        public IReadOnlyList<string> ErrorStack { get; }

        public MtpOperationException(string message, IReadOnlyList<string> errorStack, Exception? innerException = null)
            : base(errorStack.Count == 0 ? message : $"{message} {string.Join("; ", errorStack)}", innerException)
        {
            ErrorStack = errorStack;
        }
    }
}
