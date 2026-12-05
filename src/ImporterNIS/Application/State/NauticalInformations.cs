using ArcGIS.Core.Data;
using S100FC;
using S100FC.S101.ComplexAttributes;
using S100FC.S101.InformationAssociation;
using S100FC.S101.InformationTypes;
using System.Text.RegularExpressions;

namespace S100Framework.Applications.Singletons
{
    internal static class InformationBindingExtension
    {

        private static (string name, horizontalPositionUncertainty? horizontalPositionUncertainty, verticalUncertainty? verticalUncertainty)[] _archive = [];

        public static informationBinding<QualityOfBathymetricDataComposition> CreateInformationTypeSpatialQuality(this Geodatabase target, SpatialQuality spatialQuality) {
            var s = spatialQuality.spatialAccuracy[0]!;

            var index = Array.FindIndex(_archive, e => {
                if (s.verticalUncertainty is null && e.verticalUncertainty is not null) return false;
                if (s.verticalUncertainty is not null && e.verticalUncertainty is null) return false;
                if (s.verticalUncertainty is not null) {
                    if (s.verticalUncertainty.uncertaintyFixed != e.verticalUncertainty!.uncertaintyFixed) return false;
                    if (s.verticalUncertainty.uncertaintyVariableFactor != e.verticalUncertainty!.uncertaintyVariableFactor) return false;
                }

                if (s.horizontalPositionUncertainty is null && e.horizontalPositionUncertainty is not null) return false;
                if (s.horizontalPositionUncertainty is not null && e.horizontalPositionUncertainty is null) return false;
                if (s.horizontalPositionUncertainty is not null) {
                    if (s.horizontalPositionUncertainty.uncertaintyFixed != e.horizontalPositionUncertainty!.uncertaintyFixed) return false;
                    if (s.horizontalPositionUncertainty.uncertaintyVariableFactor != e.horizontalPositionUncertainty!.uncertaintyVariableFactor) return false;
                }
                return true;
            });

            string informationName = index < 0 ? string.Empty : _archive[index].name;

            if (index < 0) {
                using var informationTypeTable = target.OpenDataset<Table>(target.GetName("informationtype"));
                using var bufferInformationType = informationTypeTable.CreateRowBuffer();

                bufferInformationType["ps"] = ImporterNIS.ps101;
                bufferInformationType["code"] = spatialQuality.S100FC_code;
                bufferInformationType["attributebindings"] = spatialQuality.Flatten();

                var informationTypeRow = informationTypeTable.CreateRow(bufferInformationType);
                informationName = informationTypeRow.UID();

                _archive = [.. _archive, (informationName, s.horizontalPositionUncertainty, s.verticalUncertainty)];
            }

            // create binding
            var informationBinding = new informationBinding<QualityOfBathymetricDataComposition> {
                informationId = informationName,
                informationType = nameof(SpatialQuality),
                role = "theQualityInformation",
                roleType = "association",
            };

            return informationBinding;
        }
    }

    internal sealed class NauticalInformations
    {
        private static NauticalInformations? _instance;
        private static readonly object _lock = new object();
        private static Geodatabase? _destination;

        private readonly Dictionary<string, NauticalInformation> _nauticalInformations = [];
        private readonly Dictionary<string, informationBinding<AdditionalInformation>> _nauticalBindings = [];

        /// <summary>
        /// Initializes
        /// </summary>
        /// <param name="destination">The S100 destination geodatabase</param>
        /// <exception cref="InvalidOperationException"></exception>
        internal static void Initialize(Geodatabase destination) {
            //if (_instance != null) {
            //    throw new InvalidOperationException("Subtypes has already been initialized.");
            //}

            //lock (_lock) {
            //    if (_instance == null) {
            //        _destination = destination;
            //        _instance = new NauticalInformations();
            //    }
            //}

            _destination = destination;
            _instance = new NauticalInformations();

        }

        private NauticalInformations() {

        }

        public static NauticalInformations Instance {
            get {
                if (_instance == null)
                    throw new Exception("NauticalInformations is not initialized.");

                return _instance!;
            }
        }

        public static informationBinding<AdditionalInformation> CreateAdditionalInformation(NauticalInformation nauticalInformation) {
            return CreateInformationType(_destination!, nauticalInformation);
        }

        public informationBinding<AdditionalInformation> Add(string fileName, NauticalInformation nauticalInformation) {
            if (fileName == null)
                throw new ArgumentNullException(nameof(fileName));
            if (nauticalInformation == null)
                throw new ArgumentNullException(nameof(nauticalInformation));

            if (!this._nauticalInformations.ContainsKey(fileName.ToUpperInvariant())) {
                this._nauticalInformations.Add(fileName.ToUpperInvariant(), nauticalInformation);

                // Create informationtype
                this._nauticalBindings.Add(fileName.ToUpperInvariant(), CreateInformationType(_destination!, nauticalInformation));
            }

            return this._nauticalBindings[fileName.ToUpperInvariant()];
        }

        internal static informationBinding<AdditionalInformation> CreateInformationType(Geodatabase target, NauticalInformation nauticalInformation) {
            using var informationTypeTable = target.OpenDataset<Table>(target.GetName("informationtype"));

            var flatten = nauticalInformation.Flatten();

            //"information[0].fileReference": "101DK00N08001.TXT"
            using (var search = informationTypeTable.Search(new QueryFilter {
                WhereClause = $"attributebindings = '{flatten}'",
            }, true)) {
                if (search.MoveNext()) {
                    var attributebindings = AttributeFlattenExtensions.UnflattenInformationType<NauticalInformation>(Convert.ToString(search.Current["attributebindings"]));

                    return new informationBinding<AdditionalInformation> {
                        informationId = search.Current.UID(),                        
                        informationType = nameof(NauticalInformation),
                        role = "theInformation",
                        roleType = "association",
                    };
                }
            }

            using var bufferInformationType = informationTypeTable.CreateRowBuffer();

            bufferInformationType["ps"] = ImporterNIS.ps101;
            bufferInformationType["code"] = nauticalInformation.S100FC_code;
            bufferInformationType["attributebindings"] = flatten;

            var informationTypeRow = informationTypeTable.CreateRow(bufferInformationType);
            var informationName = informationTypeRow.UID();

            // create binding
            return new informationBinding<AdditionalInformation> {
                informationId = informationName,                
                informationType = nameof(NauticalInformation),
                role = "theInformation",
                roleType = "association",
            };
        }


        /// <summary>
        /// Returns all polygons from the collection that touch the specified geometry.
        /// </summary>
        public bool Bind(string fileName, out NauticalInformation? nauticalInformation) {
            return this._nauticalInformations.TryGetValue(fileName, out nauticalInformation);
        }

        const string fileReferencePattern = @"^101[A-Z]{2}\d{2}";
        static readonly Regex fileReferenceRegex = new Regex(fileReferencePattern);

        internal void Flush(Geodatabase destination) {
            var fileCount = 0;
            Logger.Current.Information($"Flushing Nautical Information support files");
            using (Table attachment = destination.OpenDataset<Table>(destination.GetName("attachment"))) {
                // Use InsertCursor to efficiently insert multiple features
                using (var rowBuffer = attachment.CreateRowBuffer())
                using (var insertCursor = attachment.CreateInsertCursor()) {
                    var hash = new HashSet<string>();

                    foreach (var nauticalInformation in NauticalInformations.Instance._nauticalInformations.Values) {

                        foreach (var info in nauticalInformation.information) {
                            if (hash.Contains(info!.fileReference!)) continue;

                            hash.Add(info!.fileReference!);
                            var supportFile = new S100BlueStack.Settings.SupportFile {
                                FileName = info!.fileReference!
                            };

                            var s57FileName = fileReferenceRegex.Replace(info.fileReference!, info.fileReference!.Substring(3, 2));

                            string? filePath = default;

                            if (!string.IsNullOrEmpty(ImporterNIS._notesPath)) {
                                filePath = Directory.EnumerateFiles(ImporterNIS._notesPath, s57FileName, SearchOption.AllDirectories).FirstOrDefault();
                            }

                            if (filePath == default) {
                                Logger.Current.Error($"{info.S100FC_name} Cannot find NauticalInformation fileref: {s57FileName} in {ImporterNIS._notesPath}");
                                continue;
                            }

                            // Log if file is found in a subfolder in the notes folder
                            string fileDirectory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
                            string targetFolder = Path.GetFullPath(ImporterNIS._notesPath).TrimEnd(Path.DirectorySeparatorChar);
                            bool isFileInProductionFolderRoot = string.Equals(fileDirectory, targetFolder, StringComparison.OrdinalIgnoreCase);
                            if (!isFileInProductionFolderRoot) {
                                Logger.Current.DataError(-1, "", "", $"NauticalInformation fileref: {s57FileName} found in subfolder in notes folder: {fileDirectory}");
                            }

                            supportFile.date = DateOnly.FromDateTime(File.GetLastWriteTimeUtc(filePath));

                            supportFile.s100_SupportFileFormat = Path.GetExtension(filePath).ToLower() switch {
                                ".txt" => S100FC.S100.S100_SupportFileFormat.TXT,
                                ".mp4" => S100FC.S100.S100_SupportFileFormat.VIDEO,
                                ".mov" => S100FC.S100.S100_SupportFileFormat.VIDEO,
                                ".avi" => S100FC.S100.S100_SupportFileFormat.VIDEO,
                                ".flv" => S100FC.S100.S100_SupportFileFormat.VIDEO,
                                ".webm" => S100FC.S100.S100_SupportFileFormat.VIDEO,
                                ".mkv" => S100FC.S100.S100_SupportFileFormat.VIDEO,
                                ".mpeg" => S100FC.S100.S100_SupportFileFormat.VIDEO,
                                ".mpg" => S100FC.S100.S100_SupportFileFormat.VIDEO,
                                ".xml" => S100FC.S100.S100_SupportFileFormat.XML,
                                ".xslt" => S100FC.S100.S100_SupportFileFormat.XSLT,
                                _ => throw new NotSupportedException($"Illegal file extension for support files: {Path.GetExtension(filePath).ToLower()}")
                            };

                            rowBuffer["ps"] = "S-100";
                            rowBuffer["code"] = "supportfile";
                            rowBuffer["json"] = System.Text.Json.JsonSerializer.Serialize(supportFile, ImporterNIS.jsonSerializerOptions);
                            rowBuffer["data_size"] = new FileInfo(filePath).Length;
                            rowBuffer["data"] = new MemoryStream(File.ReadAllBytes(filePath));
                            insertCursor.Insert(rowBuffer);
                            fileCount++;



                        }
                    }
                }
            }
            ;
            Logger.Current.Information($"Flushed {fileCount} nautical information support file references");
        }


    }
}


