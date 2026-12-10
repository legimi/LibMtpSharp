using System;
using System.Collections.Generic;
using Optional;

namespace LibMtpSharpStandardMacOS.Exceptions
{
    public class SendFileException : MtpOperationException
    {
        // Set when the device had already created the object before the send failed, so the caller can
        // decide whether to delete it.
        public Option<uint> ObjectId { get; }

        public SendFileException(string message, IReadOnlyList<string> errorStack, Option<uint> objectId,
            Exception? innerException = null)
            : base(message, errorStack, innerException)
        {
            ObjectId = objectId;
        }
    }
}
