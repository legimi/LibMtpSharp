using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using LibMtpSharpStandardMacOS.Enums;
using LibMtpSharpStandardMacOS.Exceptions;
using LibMtpSharpStandardMacOS.Lists;
using LibMtpSharpStandardMacOS.NativeAPI;
using LibMtpSharpStandardMacOS.Structs;
using Optional;

namespace LibMtpSharpStandardMacOS
{
    public class OpenedMtpDevice : IDisposable
    {
        private const int KindleVendorId = 0x1949;
        private readonly IntPtr _mptDeviceStructPointer;
        private readonly bool _cached;
        private readonly uint _vendorId;

        public OpenedMtpDevice(ref RawDevice rawDevice, bool cached)
        {
            _vendorId = rawDevice.DeviceEntry.VendorId;
            _cached = cached;
            _mptDeviceStructPointer = _cached
                ? LibMtpLibrary.OpenRawDevice(ref rawDevice)
                : LibMtpLibrary.OpenRawDeviceUncached(ref rawDevice);
            if (_mptDeviceStructPointer == IntPtr.Zero)
                throw new OpenDeviceException(rawDevice);
        }

        public uint GetVendorId() => _vendorId;

        public bool IsKindle() => _vendorId == KindleVendorId;

        private MtpDeviceStruct CurrentMtpDeviceStruct =>
            Marshal.PtrToStructure<MtpDeviceStruct>(_mptDeviceStructPointer);

        /// <summary>
        /// Re-reads the storage list from the device. libmtp fills it once at open and does not update the
        /// free space afterwards, so call this before reading the free space from <see cref="GetStorages"/>.
        /// </summary>
        public void RefreshStorages()
        {
            // 1 means only the storage ids were read, without the free space this refresh exists for.
            if (LibMtpLibrary.PopulateStorages(_mptDeviceStructPointer) != 0)
                throw CreateOperationException("Failed to read the storage list.");
        }

        public IEnumerable<DeviceStorageStruct> GetStorages()
        {
            var deviceStorage = Marshal.PtrToStructure<DeviceStorageStruct>(CurrentMtpDeviceStruct.storage);
            yield return deviceStorage;
            while (deviceStorage.next != IntPtr.Zero)
            {
                deviceStorage = Marshal.PtrToStructure<DeviceStorageStruct>(deviceStorage.next);
                yield return deviceStorage;
            }
        }

        private IEnumerable<FileStruct> GetFolderContent(uint storageId, uint? folderId)
        {
            if (_cached)
                throw new ApplicationException(
                    "GetFolderContent cannot be called on cached device. Open device with cached: false");
            var parentId = folderId ?? LibMtpLibrary.LibmtpFilesAndFoldersRoot;
            // libmtp returns NULL both for an empty folder and for a failed request; only a failure leaves
            // an entry on the error stack, so stale entries are dropped first.
            LibMtpLibrary.TakeErrorStack(_mptDeviceStructPointer);
            var listPtr = LibMtpLibrary.GetParentContent(_mptDeviceStructPointer, storageId, parentId);
            if (listPtr == IntPtr.Zero)
            {
                var errorStack = LibMtpLibrary.TakeErrorStack(_mptDeviceStructPointer);
                if (errorStack.Count > 0)
                    throw new MtpOperationException($"Failed to list the folder {parentId}.", errorStack);
                yield break;
            }

            using var fileList = new FileAndFolderList(listPtr);
            foreach (var file in fileList)
                yield return file;
        }

        private void ReleaseUnmanagedResources()
        {
            if (_mptDeviceStructPointer != IntPtr.Zero)
                LibMtpLibrary.ReleaseDevice(_mptDeviceStructPointer);
        }

        public IEnumerable<FileStruct> GetAllItems(uint storageId, uint parentId = LibMtpLibrary.LibmtpFilesAndFoldersRoot)
        {
            var result = new List<FileStruct>();
            var filesStruct = GetFolderContent(storageId, parentId);

            foreach (var fileStruct in filesStruct)
            {
                result.Add(fileStruct);
                if (fileStruct.Filetype != FileTypeEnum.Folder)
                    continue;

                result.AddRange(GetAllItems(storageId, fileStruct.ItemId));
            }

            return result;
        }

        public IEnumerable<FileStruct> EnumerateFiles(uint storageId,
            uint parentId = LibMtpLibrary.LibmtpFilesAndFoldersRoot) =>
            GetFolderContent(storageId, parentId).Where(x => x.Filetype != FileTypeEnum.Folder);

        public Option<FileStruct> GetFile(uint storageId, string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException(nameof(filePath));

            var pathParts = filePath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);

            return FindFileRecursive(storageId, LibMtpLibrary.LibmtpFilesAndFoldersRoot, pathParts, 0);
        }

        private Option<FileStruct> FindFileRecursive(uint storageId, uint folderId, IReadOnlyList<string> pathParts, int pathIndex)
        {
            var filesAndFolders = GetFolderContent(storageId, folderId);

            foreach (var item in filesAndFolders)
            {
                if (item.Filetype == FileTypeEnum.Folder)
                {
                    if (item.FileName == pathParts[pathIndex] && pathIndex < pathParts.Count - 1)
                    {
                        var result = FindFileRecursive(storageId, item.ItemId, pathParts, pathIndex + 1);
                        if (result.HasValue)
                            return result;
                    }
                }
                else
                {
                    if (item.FileName == pathParts[pathIndex] && pathIndex == pathParts.Count - 1)
                        return item.Some();
                }
            }

            return Option.None<FileStruct>();
        }

        public Option<FileStruct> GetDirectory(uint storageId, string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
                throw new ArgumentException(nameof(directoryPath));

            var pathParts = directoryPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);

            return FindFolderRecursive(storageId, LibMtpLibrary.LibmtpFilesAndFoldersRoot, pathParts, 0);
        }

        private Option<FileStruct> FindFolderRecursive(uint storageId, uint folderId, string[] pathParts, int pathIndex)
        {
            var filesAndFolders = GetFolderContent(storageId, folderId);

            foreach (var item in filesAndFolders)
            {
                if (item.Filetype != FileTypeEnum.Folder)
                    continue;

                if (item.FileName == pathParts[pathIndex])
                {
                    if (pathIndex == pathParts.Length - 1)
                        return item.Some();

                    var result = FindFolderRecursive(storageId, item.ItemId, pathParts, pathIndex + 1);
                    if (result.HasValue)
                        return result;
                }
            }

            return Option.None<FileStruct>();
        }

        public void CopyFileToDevice(string filePath, string destFileName, uint storageId, uint parentId = LibMtpLibrary.LibmtpFilesAndFoldersRoot)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException(nameof(filePath));
            if (string.IsNullOrWhiteSpace(destFileName))
                throw new ArgumentException(nameof(destFileName));

            var fileInfo = new FileInfo(filePath);
            var fileStruct = new FileStruct
            {
                FileName = destFileName,
                FileSize = (ulong)fileInfo.Length,
                Filetype = FileTypeEnum.Unknown,
                ParentId = parentId,
                StorageId = storageId
            };

            var result = LibMtpLibrary.SendFile(_mptDeviceStructPointer, filePath, ref fileStruct, null, IntPtr.Zero);
            if (result != 0)
                throw new CopyFileToDeviceException($"Cannot copy {fileInfo.Name} to device");
        }

        public void CopyFileFromDevice(uint fileId, string destinationPath)
        {
            if (string.IsNullOrWhiteSpace(destinationPath))
                throw new ArgumentException(nameof(destinationPath));

            var result = LibMtpLibrary.GetFileToFile(_mptDeviceStructPointer, fileId, destinationPath, null);
            if (result != 0)
            {
                LibMtpLibrary.DumpErrorStack(_mptDeviceStructPointer);
                throw new CopyFileFromDeviceException(fileId, destinationPath);
            }
        }

        public byte[] GetFileToByteArray(uint fileId)
        {
            using var memoryStream = new MemoryStream();
            var putFunc = CreatePutFunction(memoryStream, null, out _);
            LibMtpLibrary.GetFileToHandler(_mptDeviceStructPointer, fileId, putFunc, null);
            GC.KeepAlive(putFunc);
            return memoryStream.ToArray();
        }

        public byte[] GetPartialObject(uint objectId, ulong offset, uint maxBytes)
        {
            var dataPointer = IntPtr.Zero;
            uint size = 0;
            var result = LibMtpLibrary.GetPartialObject(
                _mptDeviceStructPointer,
                objectId,
                offset,
                maxBytes,
                ref dataPointer,
                ref size);
            try
            {
                if (result != 0)
                    throw CreateOperationException($"Failed to read part of the object {objectId}.");

                if (dataPointer == IntPtr.Zero || size == 0)
                    return Array.Empty<byte>();

                var data = new byte[size];
                Marshal.Copy(dataPointer, data, 0, (int)size);
                return data;
            }
            finally
            {
                if (dataPointer != IntPtr.Zero)
                {
                    LibMtpLibrary.Free(dataPointer);
                }
            }
        }

        /// <summary>
        /// Lists the direct children of a folder, folders included. Requires a device opened with cached: false.
        /// </summary>
        public IReadOnlyList<MtpObjectInfo> ListFolder(uint storageId, uint parentId)
        {
            // names are copied while the native list is still alive; it is destroyed when the enumeration ends
            return GetFolderContent(storageId, parentId).Select(MtpObjectInfo.From).ToList();
        }

        public void GetFileToStream(uint fileId, Stream destination, Func<bool> isCancelled)
        {
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));

            var putFunc = CreatePutFunction(destination, isCancelled, out var failure);
            var result = LibMtpLibrary.GetFileToHandler(_mptDeviceStructPointer, fileId, putFunc, null);
            GC.KeepAlive(putFunc);
            if (result != 0)
                throw CreateOperationException($"Failed to retrieve the file {fileId} from the device.", failure());
        }

        public uint SendFileFromStream(Stream source, string fileName, ulong size, uint storageId, uint parentId,
            Func<bool> isCancelled)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (string.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException(nameof(fileName));

            var fileStruct = new FileStruct
            {
                FileName = fileName,
                FileSize = size,
                Filetype = FileTypeEnum.Unknown,
                ParentId = parentId,
                StorageId = storageId
            };

            // Failures return Cancel rather than Error: only Cancel makes libmtp send the PTP cancel request,
            // and without it the device is left mid-transaction. The failure itself is kept for the exception.
            var failure = Option.None<Exception>();
            var buffer = new byte[64 * 1024];
            MtpDataGetFunction getFunc = (IntPtr parameters, IntPtr priv, uint wantlen, IntPtr data, out uint gotlen) =>
            {
                gotlen = 0;
                try
                {
                    if (isCancelled != null && isCancelled())
                        return (ushort)HandlerReturn.Cancel;

                    var toRead = (int)Math.Min(wantlen, (uint)buffer.Length);
                    var read = source.Read(buffer, 0, toRead);
                    if (read <= 0)
                    {
                        failure = Option.Some<Exception>(new EndOfStreamException("The source stream ended before the declared size."));
                        return (ushort)HandlerReturn.Cancel;
                    }

                    Marshal.Copy(buffer, 0, data, read);
                    gotlen = (uint)read;
                    return (ushort)HandlerReturn.Ok;
                }
                catch (Exception e)
                {
                    failure = e.Some();
                    return (ushort)HandlerReturn.Cancel;
                }
            };

            try
            {
                var result = LibMtpLibrary.SendFileFromHandler(_mptDeviceStructPointer, getFunc, ref fileStruct);
                GC.KeepAlive(getFunc);
                if (result != 0)
                {
                    // libmtp fills item_id once the object info is accepted, before the data phase.
                    var message = $"Failed to send the file {fileName} to the device.";
                    var errorStack = LibMtpLibrary.TakeErrorStack(_mptDeviceStructPointer);
                    var objectId = fileStruct.ItemId == 0 ? Option.None<uint>() : fileStruct.ItemId.Some();
                    ResyncAfterFailedSend(storageId, parentId);
                    throw failure.Match(
                        e => new SendFileException(message, errorStack, objectId, e),
                        () => new SendFileException(message, errorStack, objectId));
                }

                return fileStruct.ItemId;
            }
            finally
            {
                if (fileStruct.FileNamePtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(fileStruct.FileNamePtr);
                }
            }
        }

        // After a failed send the Kindle (0x9981) answers the next request with a stale response, so that
        // request fails with "PTP Data Expected" (0x02FE). One cheap throwaway request absorbs it; its result
        // and errors are ignored.
        private void ResyncAfterFailedSend(uint storageId, uint parentId)
        {
            LibMtpLibrary.GetChildrenCount(_mptDeviceStructPointer, storageId, parentId);
            LibMtpLibrary.TakeErrorStack(_mptDeviceStructPointer);
        }

        private static MtpDataPutFunction CreatePutFunction(Stream destination, Func<bool>? isCancelled,
            out Func<Option<Exception>> failure)
        {
            // Cancel rather than Error on a failure, for the same reason as in SendFileFromStream.
            var error = Option.None<Exception>();
            failure = () => error;
            var buffer = new byte[64 * 1024];
            return (IntPtr parameters, IntPtr priv, uint sendlen, IntPtr data, out uint putlen) =>
            {
                putlen = 0;
                try
                {
                    if (isCancelled != null && isCancelled())
                        return (ushort)HandlerReturn.Cancel;

                    var offset = 0;
                    while (offset < sendlen)
                    {
                        var count = (int)Math.Min(sendlen - (uint)offset, (uint)buffer.Length);
                        Marshal.Copy(data + offset, buffer, 0, count);
                        destination.Write(buffer, 0, count);
                        offset += count;
                    }

                    putlen = sendlen;
                    return (ushort)HandlerReturn.Ok;
                }
                catch (Exception e)
                {
                    error = e.Some();
                    return (ushort)HandlerReturn.Cancel;
                }
            };
        }

        private MtpOperationException CreateOperationException(string message) =>
            CreateOperationException(message, Option.None<Exception>());

        private MtpOperationException CreateOperationException(string message, Option<Exception> inner)
        {
            var errorStack = LibMtpLibrary.TakeErrorStack(_mptDeviceStructPointer);
            return inner.Match(
                e => new MtpOperationException(message, errorStack, e),
                () => new MtpOperationException(message, errorStack));
        }

        public void Dispose()
        {
            ReleaseUnmanagedResources();
            GC.SuppressFinalize(this);
        }

        ~OpenedMtpDevice()
        {
            ReleaseUnmanagedResources();
        }

        public uint CreateFolder(string name, uint parentStorageId, uint parentFolderId = LibMtpLibrary.LibmtpFilesAndFoldersRoot)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException(nameof(name));

            var newFolderId =
                LibMtpLibrary.CreateFolder(_mptDeviceStructPointer, name, parentFolderId, parentStorageId);
            if (newFolderId == 0)
                throw new FolderCreationException(name, parentFolderId, parentStorageId);
            return newFolderId;
        }

        public void DeleteObject(uint objectId)
        {
            if (0 != LibMtpLibrary.DeleteObject(_mptDeviceStructPointer, objectId))
                throw new ApplicationException($"Failed to delete the object with it {objectId}");
        }
    }
}