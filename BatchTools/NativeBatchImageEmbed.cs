using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;
using CadException = Autodesk.AutoCAD.Runtime.Exception;
using ErrorStatus = Autodesk.AutoCAD.Runtime.ErrorStatus;

namespace XYDSignTool
{
    internal static class NativeBatchImageEmbed
    {
        internal const int Dib = 0;
        internal const string SupportedImagePatterns = "*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff";
        private const int EnhancedMetafile = 1;
        // Larger static DIB presentations can survive DWG storage but render blank in AutoCAD.
        // Each tile stays below 1 MiB of BGR pixels while retaining the original resolution.
        private const int TileSide = 512;
        private static readonly Lazy<NativeApi> Api = new Lazy<NativeApi>(() => new NativeApi());
        private static readonly HashSet<string> SupportedExtensions = new HashSet<string>(
            SupportedImagePatterns.Split(';').Select(pattern => pattern.Substring(1)), StringComparer.OrdinalIgnoreCase);

        internal static ObjectId[] Import(Document document, string folder, Point3d insertionUcs,
            double size, bool sizeByWidth, double gapX, double gapY, bool byRows, int rowOrColumnCount, int format)
        {
            var files = new List<string>();
            NativeApi.ImageFileCallback onFile = path => files.Add(path);
            CheckResult(Api.Value.EnumerateImages(folder, onFile), "读取图片文件夹失败");
            GC.KeepAlive(onFile);
            if (files.Count == 0)
            {
                document.Editor.WriteMessage("\n[批量嵌图] 文件夹中没有支持的图片。");
                return Array.Empty<ObjectId>();
            }
            return ImportPaths(document, files, insertionUcs, size, sizeByWidth, gapX, gapY,
                byRows, rowOrColumnCount, format);
        }

        internal static ObjectId[] ImportFiles(Document document, string[] selectedFiles, Point3d insertionUcs,
            double size, bool sizeByWidth, double gapX, double gapY, bool byRows, int rowOrColumnCount, int format)
        {
            var files = new List<string>(selectedFiles.Length);
            foreach (string path in selectedFiles.Distinct(StringComparer.Ordinal))
            {
                if (SupportedExtensions.Contains(Path.GetExtension(path))) files.Add(path);
                else document.Editor.WriteMessage($"\n[批量嵌图] 跳过 {Path.GetFileName(path)}，文件格式不受支持。");
            }
            if (files.Count == 0)
            {
                document.Editor.WriteMessage("\n[批量嵌图] 所选文件中没有支持的图片。");
                return Array.Empty<ObjectId>();
            }
            var orderedFiles = files.OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ThenBy(path => path, StringComparer.Ordinal).ToList();
            return ImportPaths(document, orderedFiles, insertionUcs, size, sizeByWidth, gapX, gapY,
                byRows, rowOrColumnCount, format);
        }

        private static ObjectId[] ImportPaths(Document document, List<string> files, Point3d insertionUcs,
            double size, bool sizeByWidth, double gapX, double gapY, bool byRows, int rowOrColumnCount, int format)
        {
            var editor = document.Editor;
            var database = document.Database;
            var spaceId = database.CurrentSpaceId;
            using (var transaction = database.TransactionManager.StartOpenCloseTransaction())
            {
                var layer = (LayerTableRecord)transaction.GetObject(database.Clayer, OpenMode.ForRead);
                if (layer.IsLocked) throw new InvalidOperationException("当前图层已锁定，请切换到可编辑图层。");
            }

            var api = Api.Value;
            var anchor = insertionUcs.TransformBy(editor.CurrentUserCoordinateSystem);
            var inserted = new List<ImportedImage>(files.Count);
            var dimensions = new List<ImageSize>(files.Count);
            var allFrames = new List<ObjectId>();
            ObjectId[] results = Array.Empty<ObjectId>();
            dynamic acadApplication = Application.AcadApplication;
            dynamic olePreferences = acadApplication.Preferences.System;
            bool showScale = olePreferences.DisplayOLEScale;
            object commandEcho = Application.GetSystemVariable("CMDECHO");
            CheckResult(api.BeginClipboard(Application.MainWindow.Handle, out var clipboard), "打开剪贴板失败");
            try
            {
                editor.WriteMessage($"\n[批量嵌图] 找到 {files.Count} 张图片，开始导入。");
                if (showScale) olePreferences.DisplayOLEScale = false;
                Application.SetSystemVariable("CMDECHO", (short)0);
                foreach (var file in files)
                {
                    try
                    {
                        var image = PasteFile(document, spaceId, insertionUcs, api, clipboard, file, format);
                        inserted.Add(image);
                        dimensions.Add(image.Size);
                        foreach (var tile in image.Tiles) allFrames.Add(tile.Id);
                    }
                    catch (InvalidOleImageException ex)
                    {
                        editor.WriteMessage($"\n[批量嵌图] 跳过 {Path.GetFileName(file)}，{ex.Message}");
                    }
                }

                if (inserted.Count > 0)
                {
                    var placements = new ImagePlacement[inserted.Count];
                    CheckResult(api.LayoutImages(dimensions.ToArray(), inserted.Count, sizeByWidth ? 1 : 0,
                        size, gapX, gapY, byRows ? 1 : 0, rowOrColumnCount, placements), "计算排版失败");
                    results = PositionImages(database, inserted, anchor, placements);
                }
            }
            catch (CadException ex) when (ex.ErrorStatus == ErrorStatus.UserBreak)
            {
                EraseNewObjects(database, spaceId, allFrames);
                throw new OperationCanceledException("批量嵌图已取消。", ex);
            }
            catch
            {
                EraseNewObjects(database, spaceId, allFrames);
                throw;
            }
            finally
            {
                int restored = api.EndClipboard(clipboard);
                if (restored < 0)
                    editor.WriteMessage($"\n[批量嵌图] 无法还原原剪贴板内容（0x{restored:X8}）。");
                try { Application.SetSystemVariable("CMDECHO", commandEcho); }
                catch (CadException ex)
                {
                    editor.WriteMessage("\n[批量嵌图] 无法恢复 CMDECHO。 " + ex.Message);
                }
                if (showScale)
                {
                    try { olePreferences.DisplayOLEScale = true; }
                    catch (COMException ex)
                    {
                        editor.WriteMessage("\n[批量嵌图] 无法恢复 OLE 缩放提示设置。 " + ex.Message);
                    }
                }
            }

            editor.WriteMessage($"\n[批量嵌图] 已嵌入 {inserted.Count} 张，跳过 {files.Count - inserted.Count} 张。");
            return results;
        }

        private static ImportedImage PasteFile(Document document, ObjectId spaceId, Point3d insertionUcs,
            NativeApi api, IntPtr clipboard, string path, int format)
        {
            EnsureClipboardIsCurrent(api, clipboard);
            int opened = api.OpenImage(path, out var bitmap, out int width, out int height);
            if (opened < 0)
                throw new InvalidOleImageException($"无法读取图片（0x{opened:X8}）。");

            var image = new ImportedImage(new ImageSize { Width = width, Height = height });
            var pasted = new List<ObjectId>();
            try
            {
                for (int y = 0; y < height;)
                {
                    int tileHeight = Math.Min(TileSide, height - y);
                    for (int x = 0; x < width;)
                    {
                        int tileWidth = Math.Min(TileSide, width - x);
                        var newObjects = new List<ObjectId>();
                        try
                        {
                            ObjectId frame;
                            try
                            {
                                PublishTile(api, clipboard, bitmap, x, y, tileWidth, tileHeight, format);
                                frame = PasteImage(document, spaceId, insertionUcs, newObjects);
                            }
                            catch (InvalidOleImageException) when (format == Dib && newObjects.Count == 0)
                            {
                                PublishTile(api, clipboard, bitmap, x, y, tileWidth, tileHeight, EnhancedMetafile);
                                frame = PasteImage(document, spaceId, insertionUcs, newObjects);
                            }
                            EnsureClipboardIsCurrent(api, clipboard);
                            image.Tiles.Add(new ImageTile(frame, x, y, tileWidth, tileHeight));
                        }
                        catch (InvalidOleImageException ex)
                        {
                            throw new InvalidOleImageException($"像素位置 ({x}, {y}) 的图片块导入失败。{ex.Message}");
                        }
                        finally { pasted.AddRange(newObjects); }
                        x += tileWidth;
                    }
                    y += tileHeight;
                }
                return image;
            }
            catch
            {
                EraseNewObjects(document.Database, spaceId, pasted);
                throw;
            }
            finally { api.CloseImage(bitmap); }
        }

        private static void PublishTile(NativeApi api, IntPtr clipboard, IntPtr bitmap,
            int x, int y, int width, int height, int format)
        {
            int published = api.PublishRegion(clipboard, bitmap, x, y, width, height, format);
            EnsureClipboardIsCurrent(api, clipboard);
            if (published < 0)
                throw new InvalidOleImageException($"无法准备图片数据（0x{published:X8}）。");
        }

        private static ObjectId PasteImage(Document document, ObjectId spaceId, Point3d insertionUcs,
            List<ObjectId> newObjects)
        {
            var database = document.Database;
            ObjectEventHandler onAppended = (sender, args) => newObjects.Add(args.DBObject.ObjectId);
            database.ObjectAppended += onAppended;
            try
            {
                document.Editor.Command("_.PASTECLIP", "_non", insertionUcs);
            }
            catch (CadException ex) when (ex.ErrorStatus != ErrorStatus.UserBreak)
            {
                throw new InvalidOleImageException("CAD 无法粘贴位图。 " + ex.Message);
            }
            finally
            {
                database.ObjectAppended -= onAppended;
            }

            ObjectId result = ObjectId.Null;
            using (var transaction = database.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in newObjects)
                {
                    if (id.IsNull || id.IsErased) continue;
                    var obj = transaction.GetObject(id, OpenMode.ForRead);
                    if (obj.OwnerId != spaceId || !(obj is Entity)) continue;
                    if (!result.IsNull)
                        throw new InvalidOleImageException("CAD 为同一张图片生成了多个对象。");
                    if (!(obj is Ole2Frame frame))
                        throw new InvalidOleImageException("CAD 生成了 " + obj.GetRXClass().DxfName + "，预期为内嵌图片。");
                    if (!HasImagePresentation(frame))
                        throw new InvalidOleImageException($"CAD 生成的 OLE 类型为 {(int)frame.Type}，缺少内嵌图像。");
                    result = id;
                }
            }
            if (result.IsNull)
                throw new InvalidOleImageException($"CAD 粘贴后未在当前空间生成图像（新建对象 {newObjects.Count} 个）。");
            return result;
        }

        private static bool HasImagePresentation(Ole2Frame frame)
        {
            // A static frame stores a presentation. Its OleObject getter requires an editable OLE server.
            var type = frame.Type;
            return !frame.IsLinked && (type == Ole2Frame.ItemType.Static ||
                (type == Ole2Frame.ItemType.Embedded && frame.OleObject != null));
        }

        private static ObjectId[] PositionImages(Database database, List<ImportedImage> images, Point3d anchor,
            ImagePlacement[] placements)
        {
            var ids = new ObjectId[images.Count];
            using (var transaction = database.TransactionManager.StartTransaction())
            {
                for (int index = 0; index < images.Count; ++index)
                {
                    var image = images[index];
                    var placement = placements[index];
                    double imageLeft = anchor.X + placement.X;
                    double imageTop = anchor.Y - placement.Y;
                    var members = new ObjectIdCollection();
                    foreach (var tile in image.Tiles)
                    {
                        var frame = (Ole2Frame)transaction.GetObject(tile.Id, OpenMode.ForWrite);
                        double left = imageLeft + placement.Width * tile.X / image.Size.Width;
                        double top = imageTop - placement.Height * tile.Y / image.Size.Height;
                        double right = imageLeft + placement.Width * (tile.X + tile.Width) / image.Size.Width;
                        double bottom = imageTop - placement.Height * (tile.Y + tile.Height) / image.Size.Height;
                        if (double.IsInfinity(right) || double.IsInfinity(bottom) || !(right > left && top > bottom))
                            throw new InvalidOperationException("图片尺寸或间距超出 CAD 坐标精度。");
                        frame.Position3d = new Rectangle3d(new Point3d(left, top, anchor.Z),
                            new Point3d(right, top, anchor.Z), new Point3d(left, bottom, anchor.Z),
                            new Point3d(right, bottom, anchor.Z));
                        frame.AutoOutputQuality = 0;
                        frame.OutputQuality = 2;
                        frame.LockAspect = true;
                        members.Add(tile.Id);
                    }
                    ids[index] = members[0];
                    if (members.Count > 1)
                    {
                        var groups = (DBDictionary)transaction.GetObject(database.GroupDictionaryId, OpenMode.ForWrite);
                        using (var group = new Group("XYD 批量嵌图", true))
                        {
                            ids[index] = groups.SetAt("*", group);
                            transaction.AddNewlyCreatedDBObject(group, true);
                            group.Append(members);
                        }
                    }
                }
                transaction.Commit();
            }
            return ids;
        }

        private static void EraseNewObjects(Database database, ObjectId spaceId, List<ObjectId> newObjects)
        {
            if (newObjects.Count == 0) return;
            using (var transaction = database.TransactionManager.StartTransaction())
            {
                // Remove entities before any image definition created by a failed paste.
                for (int index = newObjects.Count - 1; index >= 0; --index)
                {
                    var id = newObjects[index];
                    if (id.IsNull || id.IsErased) continue;
                    var obj = transaction.GetObject(id, OpenMode.ForRead);
                    if (!(obj is Entity) || obj.OwnerId != spaceId) continue;
                    transaction.GetObject(id, OpenMode.ForWrite, false, true).Erase();
                }
                foreach (var id in newObjects)
                {
                    if (id.IsNull || id.IsErased) continue;
                    if (transaction.GetObject(id, OpenMode.ForRead) is RasterImageDef)
                        transaction.GetObject(id, OpenMode.ForWrite).Erase();
                }
                transaction.Commit();
            }
        }

        private static void EnsureClipboardIsCurrent(NativeApi api, IntPtr clipboard)
        {
            if (api.ClipboardIsCurrent(clipboard) == 0)
                throw new InvalidOperationException("检测到剪贴板已被其他程序更新，本次导入已撤销。");
        }

        private static void CheckResult(int result, string operation)
        {
            if (result < 0) throw new InvalidOperationException($"{operation}（0x{result:X8}）。");
        }

        private sealed class InvalidOleImageException : Exception
        {
            public InvalidOleImageException(string message) : base(message) { }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ImageSize
        {
            public int Width, Height;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ImagePlacement
        {
            public double X, Y, Width, Height;
        }

        private sealed class ImportedImage
        {
            public readonly ImageSize Size;
            public readonly List<ImageTile> Tiles = new List<ImageTile>();

            public ImportedImage(ImageSize size) { Size = size; }
        }

        private readonly struct ImageTile
        {
            public readonly ObjectId Id;
            public readonly int X, Y, Width, Height;

            public ImageTile(ObjectId id, int x, int y, int width, int height)
            {
                Id = id;
                X = x;
                Y = y;
                Width = width;
                Height = height;
            }
        }

        private sealed class NativeApi
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            public delegate void ImageFileCallback([MarshalAs(UnmanagedType.LPWStr)] string path);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            public delegate int Enumerate([MarshalAs(UnmanagedType.LPWStr)] string folder, ImageFileCallback onFile);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            public delegate int Begin(IntPtr owner, out IntPtr clipboard);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            public delegate int Open([MarshalAs(UnmanagedType.LPWStr)] string path,
                out IntPtr image, out int width, out int height);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            public delegate int Publish(IntPtr clipboard, IntPtr image, int x, int y, int width, int height, int format);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            public delegate void Close(IntPtr image);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            public delegate int ClipboardOperation(IntPtr clipboard);
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            public delegate int Layout([In] ImageSize[] sizes, int count, int sizeByWidth, double size,
                double gapX, double gapY, int byRows, int rowOrColumnCount, [Out] ImagePlacement[] placements);

            public readonly Enumerate EnumerateImages;
            public readonly Begin BeginClipboard;
            public readonly Open OpenImage;
            public readonly Publish PublishRegion;
            public readonly Close CloseImage;
            public readonly ClipboardOperation ClipboardIsCurrent, EndClipboard;
            public readonly Layout LayoutImages;

            public NativeApi()
            {
                const string moduleName = "XYDImageEmbed.dll";
                const uint searchDllDirectoryAndSystem32 = 0x00000100 | 0x00000800;
                string directory = Path.GetDirectoryName(typeof(NativeBatchImageEmbed).Assembly.Location);
                string path = Path.Combine(directory, moduleName);
                var module = LoadLibraryEx(path, IntPtr.Zero, searchDllDirectoryAndSystem32);
                if (module == IntPtr.Zero)
                    throw new InvalidOperationException("无法加载 " + path + "。请安装完整的 XYD 工具集。",
                        new Win32Exception(Marshal.GetLastWin32Error()));
                try
                {
                    EnumerateImages = Bind<Enumerate>(module, "XydEnumerateImages");
                    BeginClipboard = Bind<Begin>(module, "XydBeginImageClipboard");
                    OpenImage = Bind<Open>(module, "XydOpenImage");
                    PublishRegion = Bind<Publish>(module, "XydPublishImageRegion");
                    CloseImage = Bind<Close>(module, "XydCloseImage");
                    ClipboardIsCurrent = Bind<ClipboardOperation>(module, "XydImageClipboardIsCurrent");
                    EndClipboard = Bind<ClipboardOperation>(module, "XydEndImageClipboard");
                    LayoutImages = Bind<Layout>(module, "XydLayoutImages");
                }
                catch
                {
                    FreeLibrary(module);
                    throw;
                }
            }

            private static T Bind<T>(IntPtr module, string name) where T : class
            {
                var address = GetProcAddress(module, name);
                if (address == IntPtr.Zero)
                    throw new InvalidOperationException("嵌图模块缺少 " + name + "。请安装完整的 XYD 工具集。");
                return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
            }

            [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode,
                SetLastError = true, ExactSpelling = true)]
            private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

            [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
            private static extern IntPtr GetProcAddress(IntPtr module, string name);

            [DllImport("kernel32.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool FreeLibrary(IntPtr module);
        }
    }
}
