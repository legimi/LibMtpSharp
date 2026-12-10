using System;
using LibMtpSharpStandardMacOS.Structs;

namespace LibMtpSharpStandardMacOS.Lists
{
    internal class FileAndFolderList : UnmanagedList<FileStruct>
    {
        public FileAndFolderList(IntPtr listPtr)
            : base(listPtr)
        {
        }

        protected override IntPtr GetPointerToNextItem(ref FileStruct item) => item.next;

        protected override void FreeItem(IntPtr item)
        {
            NativeAPI.LibMtpLibrary.DestroyFile(item);
        }
    }
}