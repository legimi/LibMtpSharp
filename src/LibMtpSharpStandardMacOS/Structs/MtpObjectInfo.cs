using LibMtpSharpStandardMacOS.Enums;

namespace LibMtpSharpStandardMacOS.Structs
{
    /// <summary>
    /// Managed copy of a file or folder entry. Owns no native memory, so it stays valid after the
    /// native list it was read from has been destroyed.
    /// </summary>
    public sealed class MtpObjectInfo
    {
        public MtpObjectInfo(uint itemId, uint parentId, uint storageId, string name, ulong size, long modificationDate,
            bool isFolder)
        {
            ItemId = itemId;
            ParentId = parentId;
            StorageId = storageId;
            Name = name;
            Size = size;
            ModificationDate = modificationDate;
            IsFolder = isFolder;
        }

        public uint ItemId { get; }

        public uint ParentId { get; }

        public uint StorageId { get; }

        public string Name { get; }

        public ulong Size { get; }

        /// <summary>
        /// Raw value reported by the device (seconds since the Unix epoch).
        /// </summary>
        public long ModificationDate { get; }

        public bool IsFolder { get; }

        internal static MtpObjectInfo From(FileStruct file) =>
            new MtpObjectInfo(file.ItemId, file.ParentId, file.StorageId, file.FileName, file.FileSize,
                file.ModificationDate, file.Filetype == FileTypeEnum.Folder);
    }
}
