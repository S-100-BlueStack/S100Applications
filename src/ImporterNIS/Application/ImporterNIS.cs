//#define CREATE_SUBTYPES

using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;

using ImporterNIS.Singletons;
using S100FC;
using S100FC.S101;
using S100FC.S101.ComplexAttributes;
using S100FC.S101.FeatureAssociation;
using S100FC.S101.FeatureTypes;
using S100FC.S101.InformationAssociation;
using S100FC.S101.SimpleAttributes;
using S100Framework.Applications.S57.esri;
using S100Framework.Applications.Singletons;
using System.Buffers;
using System.Data;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text.Json;
using System.Text.RegularExpressions;
using VortexLoader.Singletons;
using YamlDotNet.Core;

[assembly: InternalsVisibleTo("TestNisImporter")]
namespace S100Framework.Applications
{
    internal static partial class ImporterNIS
    {

        internal static readonly JsonSerializerOptions jsonSerializerOptions = new JsonSerializerOptions {
            WriteIndented = false,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNameCaseInsensitive = true,
        }.AppendTypeInfoResolver();

        //  https://github.com/iho-ohi/S-57-to-S-101-conversion-sub-WG
        internal static string _notesPath = "";
        internal static string _scaminFilesPath = "";

        internal static string ps101 = S100FC.S101.Summary.ProductId;
        internal static string ps128 = S100FC.S128.Summary.ProductId;
        internal static string s101version = S100FC.S101.Summary.Version.ToString();
        internal static Geodatabase? _geodatabase;

        public static QueryFilter QueryFilter { get; internal set; } = new();

        public static bool Load(Func<Geodatabase> createTargetGeodatabase, ImportOptions options) {
            Logger.Current.Information("Starting");

            Func<Geodatabase> createGeodatabase = () => { throw new NotImplementedException(); };
            Func<Geodatabase> createGeodatabaseElectronicProduct = () => { throw new NotImplementedException(); };

            // default value - overwritten by args
            //var s128 = true;

            // default value - overwritten by args
            var skinOfEarthOnly = false;
            string status = null!;
            bool validationPassed = true;

            int maximumDisplayScale = 0;
            int minimumDisplayScale = int.MaxValue;

            string? filter = "";

            bool clip = false;

            maximumDisplayScale = options.MaximumDisplayScale ?? 0;
            minimumDisplayScale = options.MinimumDisplayScale ?? int.MaxValue;
            createGeodatabase = GeodatabaseFactory.Create(options.Source!);
            createGeodatabaseElectronicProduct = string.IsNullOrWhiteSpace(options.S128)
                ? createTargetGeodatabase
                : GeodatabaseFactory.Create(options.S128);
            _notesPath = options.NotesPath ?? "";
            _scaminFilesPath = options.ScaminFilesPath ?? "";
            skinOfEarthOnly = bool.TryParse(options.SkinOfEarthOnly, out var skinOnly) && skinOnly;
            filter = options.Filter;
            clip = options.Clipping;

            Func<Action<Geodatabase>, Geodatabase, bool> Store = (a, database) => {
                database.ApplyEdits(() => {
                    a.Invoke(database);
                });
                return true;
            };

            //using (var destination = createTargetGeodatabase()) {
            //    if (destination.IsTraditionallyVersioned()) {
            //        Store = (a, _) => {
            //            _.ApplyEdits(() => {
            //                a.Invoke(_);
            //            }, true);
            //            return true;
            //        };
            //    }
            //}

            //RegisterConverters();

            //goto __skip_truncate;

            //  Truncate geodatabase
            using (Geodatabase destination = createTargetGeodatabase()) {
                var featureClasses = destination.GetDefinitions<FeatureClassDefinition>();

                foreach (var featureClass in featureClasses) {
                    using var _ = destination.OpenDataset<FeatureClass>(featureClass.GetName());

                    Store((destination) => {
                        Logger.Current.Debug($"Deleting data from destination: {_.GetName()}");

                        using (var seach = _.Search(new QueryFilter {
                            WhereClause = "1=1",
                            SubFields = "OBJECTID",
                        }, false)) {
                            while (seach.MoveNext()) {
                                seach.Current.Delete();
                            }
                        }

                    }, destination);
                }

                var tables = destination.GetDefinitions<TableDefinition>();

                foreach (var table in tables) {
                    if (table.GetName().Split(',')[^1].EndsWith("configuration")) continue;

                    using var _ = destination.OpenDataset<Table>(table.GetName());

                    Store((destination) => {
                        Logger.Current.Debug($"Deleting data from destination: {_.GetName()}");

                        using (var seach = _.Search(new QueryFilter {
                            WhereClause = "1=1",
                            SubFields = "OBJECTID",
                        }, false)) {
                            while (seach.MoveNext()) {
                                seach.Current.Delete();
                            }
                        }
                    }, destination);
                }
            }

            ConversionAnalytics.Initialize();

        __skip_truncate:
            long[] scalesCompilation = [];

            S101ProductCoverage[] s101ProductCoverages = [];
            //using (var destination = createTargetGeodatabase()) 
            {
                QueryFilter.WhereClause = $"(PLTS_COMP_SCALE >= {maximumDisplayScale} AND PLTS_COMP_SCALE < {minimumDisplayScale}) AND (Shape IS NOT NULL)";

                using (Geodatabase source = createGeodatabase()) {
                    Logger.Current.Debug($"Converting Product Coverages");

                    using var electronicProducts = createGeodatabaseElectronicProduct();

                    foreach (var featureClass in electronicProducts.GetDefinitions<FeatureClassDefinition>()) {
                        using var _ = electronicProducts.OpenDataset<FeatureClass>(featureClass.GetName());

                        Store((electronicProducts) => {
                            using (var seach = _.Search(new QueryFilter {
                                WhereClause = $"upper(ps) = 'S-128'",
                                SubFields = "OBJECTID",
                            }, false)) {
                                while (seach.MoveNext()) {
                                    seach.Current.Delete();
                                }
                            }
                        }, electronicProducts);
                    }
                    foreach (var table in electronicProducts.GetDefinitions<TableDefinition>()) {
                        if (table.GetName().Split(',')[^1].EndsWith("configuration")) continue;

                        using var _ = electronicProducts.OpenDataset<Table>(table.GetName());

                        Store((electronicProducts) => {
                            using (var seach = _.Search(new QueryFilter {
                                WhereClause = $"upper(ps) = 'S-128'",
                                SubFields = "OBJECTID",
                            }, false)) {
                                while (seach.MoveNext()) {
                                    seach.Current.Delete();
                                }
                            }
                        }, electronicProducts);
                    }

                    Store((d) => S57_ProductCoverage_Full(source, electronicProducts, QueryFilter, minimumDisplayScale, ref s101ProductCoverages, filter, (products) => {
                        using var metadataAFeatureClass = source.OpenDataset<FeatureClass>(source.GetName("MetaDataA"));

                        void CreateProducts(Geodatabase target101) {
                            using (var featureClass = target101.OpenDataset<FeatureClass>(target101.GetName("surface"))) {
                                using var buffer = featureClass.CreateRowBuffer();
                                buffer["ps"] = ps101;

                                foreach (var c in products) {
                                    buffer["code"] = c.DataCoverage.GetType().Name;
                                    buffer["attributebindings"] = c.DataCoverage.Flatten();
                                    buffer["informationbindings"] = "{}";
                                    buffer["featurebindings"] = "{}";
                                    //buffer["specificusage"] = c.specificUsage;
                                    buffer["compilationscale"] = optimumDisplayScaleConverter(c.PLTS_COMP_SCALE);
                                    buffer["sourceIdentifier"] = c.DataCoverage.sourceIdentifier;

                                    foreach (var p in c.Coverage.Split()) {
                                        SetShape(buffer, p);
                                        using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                                        var name = featureN.UID();
                                    }
                                }

                                foreach (var c in products) {
                                    (VerticalDatumOfData VerticalDatum, Polygon Shape)[] verticalDatums = [];

                                    foreach (var p in c.Coverage.Split()) {
                                        var m_vdat = Geometries.Features<MetaDataA>(metadataAFeatureClass, new SpatialQueryFilter {
                                            WhereClause = $"(PLTS_COMP_SCALE = {c.PLTS_COMP_SCALE}) AND fcsubtype = 55",
                                            SpatialRelationship = SpatialRelationship.Contains,
                                            FilterGeometry = p,
                                        });

                                        var _geometry = (Polygon)p.Clone();
                                        if (m_vdat.Any()) {
                                            Polygon[] polygons = [];
                                            foreach (var __m_vdat in m_vdat) {
                                                verticalDatums = [.. verticalDatums, (new VerticalDatumOfData {
                                                    verticalDatum = GetVerticalDatum(__m_vdat.VERDAT!.Value, __m_vdat.Shape!)!.value,
                                                }, (Polygon)__m_vdat.Shape!.Clone())];
                                                polygons = [.. polygons, (Polygon)__m_vdat.Shape!.Clone()];
                                            }

                                            var union = GeometryEngine.Instance.Union(polygons);

                                            var difference = GeometryEngine.Instance.Difference(_geometry, union);

                                            if (difference is Polygon polygon) {
                                                foreach (var part in polygon.Split()) {
                                                    verticalDatums = [.. verticalDatums, (new VerticalDatumOfData {
                                                        verticalDatum = c.VDAT!.value,
                                                    }, part)];
                                                }
                                            }
                                            else
                                                System.Diagnostics.Debugger.Break();
                                        }
                                        else {
                                            foreach (var part in _geometry.Split()) {
                                                verticalDatums = [.. verticalDatums, (new VerticalDatumOfData {
                                                    verticalDatum = c.VDAT!.value,
                                                }, part)];
                                            }
                                        }
                                    }

                                    foreach (var s in verticalDatums) {
                                        buffer["code"] = s.VerticalDatum.GetType().Name;
                                        buffer["attributebindings"] = s.VerticalDatum.Flatten();
                                        buffer["informationbindings"] = "{}";
                                        buffer["featurebindings"] = "{}";
                                        buffer["compilationscale"] = optimumDisplayScaleConverter(c.PLTS_COMP_SCALE);
                                        buffer["sourceIdentifier"] = s.VerticalDatum.sourceIdentifier;

                                        SetShape(buffer, s.Shape);
                                        using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                                        var name = featureN.UID();

                                        VerticalDatums.Instance.Add(s.Shape, s.VerticalDatum.verticalDatum);
                                    }
                                }

                                foreach (var c in products) {
                                    (SoundingDatum SoundingDatum, Polygon Shape)[] soundingDatums = [];

                                    foreach (var p in c.Coverage.Split()) {
                                        var m_sdat = Geometries.Features<MetaDataA>(metadataAFeatureClass, new SpatialQueryFilter {
                                            WhereClause = $"(PLTS_COMP_SCALE = {c.PLTS_COMP_SCALE}) AND fcsubtype = 45",
                                            SpatialRelationship = SpatialRelationship.Contains,
                                            FilterGeometry = p,
                                        });

                                        var _geometry = (Polygon)p.Clone();

                                        if (m_sdat.Any()) {
                                            Polygon[] polygons = [];
                                            foreach (var __m_sdat in m_sdat) {
                                                soundingDatums = [.. soundingDatums, (new SoundingDatum {
                                                    verticalDatum = GetSoundingDatum(__m_sdat.VERDAT!.Value, __m_sdat.Shape!)!.value,
                                                }, (Polygon)__m_sdat.Shape!.Clone())];
                                                polygons = [.. polygons, (Polygon)__m_sdat.Shape!.Clone()];
                                            }

                                            var union = GeometryEngine.Instance.Union(polygons);

                                            var difference = GeometryEngine.Instance.Difference(_geometry, union);

                                            if (difference is Polygon polygon) {
                                                foreach (var part in polygon.Split()) {
                                                    soundingDatums = [.. soundingDatums, (new SoundingDatum {
                                                    verticalDatum = c.SDAT!.value,
                                                }, part)];
                                                }
                                            }
                                            else
                                                System.Diagnostics.Debugger.Break();
                                        }
                                        else {
                                            foreach (var part in _geometry.Split()) {
                                                soundingDatums = [.. soundingDatums, (new SoundingDatum {
                                                    verticalDatum = c.SDAT!.value,
                                                }, part)];
                                            }
                                        }
                                    }

                                    foreach (var s in soundingDatums) {
                                        buffer["code"] = s.SoundingDatum.GetType().Name;
                                        buffer["attributebindings"] = s.SoundingDatum.Flatten();
                                        buffer["informationbindings"] = "{}";
                                        buffer["featurebindings"] = "{}";
                                        buffer["compilationscale"] = optimumDisplayScaleConverter(c.PLTS_COMP_SCALE);
                                        buffer["sourceIdentifier"] = s.SoundingDatum.sourceIdentifier;

                                        SetShape(buffer, s.Shape);
                                        using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                                        var name = featureN.UID();

                                        SoundingDatums.Instance.Add(s.Shape, s.SoundingDatum.verticalDatum);
                                    }
                                }
                            }
                        }

                        if (createTargetGeodatabase.Equals(createGeodatabaseElectronicProduct))
                            CreateProducts(d);
                        else {
                            using var s101 = createTargetGeodatabase();

                            Store((database) => {
                                CreateProducts(database);
                            }, s101);
                        }
                    }), electronicProducts);
                }
            }

            scalesCompilation = s101ProductCoverages.Select(e => (long)e.PLTS_COMP_SCALE).Distinct().OrderByDescending(e => e).ToArray();

            //  Building query filters
            foreach (var scale in scalesCompilation) {
                if (!clip) {
                    if (Array.IndexOf(scalesCompilation, scale) == 0) {
                        QueryFilter.WhereClause = $"(PLTS_COMP_SCALE >= {scale} AND PLTS_COMP_SCALE < {minimumDisplayScale}) AND (Shape IS NOT NULL)";
                    }
                    else {
                        QueryFilter.WhereClause = $"(PLTS_COMP_SCALE >= {scale} AND PLTS_COMP_SCALE < {scalesCompilation[Array.IndexOf(scalesCompilation, scale) - 1]}) AND (Shape IS NOT NULL)";
                    }
                }
                else {
                    if (Array.IndexOf(scalesCompilation, scale) == 0) {
                        QueryFilter.WhereClause = $"(PLTS_COMP_SCALE >= {scale} AND PLTS_COMP_SCALE < {minimumDisplayScale}) AND (Shape IS NOT NULL)";
                    }
                    else {
                        QueryFilter.WhereClause = $"(PLTS_COMP_SCALE >= {scale} AND PLTS_COMP_SCALE < {scalesCompilation[Array.IndexOf(scalesCompilation, scale) - 1]}) AND (Shape IS NOT NULL)";

                        Polygon[] clipping = [];
                        foreach (var e in s101ProductCoverages.Where(e => e.PLTS_COMP_SCALE >= scale && e.PLTS_COMP_SCALE < scalesCompilation[Array.IndexOf(scalesCompilation, scale) - 1])) {
                            var shape = e.Coverage;
                            var ring = shape.GetExteriorRing(0, true);
                            clipping = [.. clipping, ring];
                        }

                        using (var destination = createTargetGeodatabase()) {
                            foreach (var queryPolygon in clipping) {
                                using (var featureClass = destination.OpenDataset<FeatureClass>(destination.GetName("point"))) {
                                    var targetSR = featureClass.GetDefinition().GetSpatialReference();
                                    var queryPolygonProjected = (Polygon)GeometryEngine.Instance.Project(queryPolygon, targetSR);

                                    var spatialFilter = new SpatialQueryFilter {
                                        WhereClause = "UPPER(ps) = 'S-101' AND (Shape IS NOT NULL)",
                                        FilterGeometry = queryPolygonProjected,
                                        SpatialRelationship = SpatialRelationship.Contains
                                    };
                                    Store((destination) => {
                                        featureClass.DeleteRows(spatialFilter);
                                    }, destination);
                                }

                                using (var featureClass = destination.OpenDataset<FeatureClass>(destination.GetName("pointset"))) {
                                    var targetSR = featureClass.GetDefinition().GetSpatialReference();
                                    var queryPolygonProjected = (Polygon)GeometryEngine.Instance.Project(queryPolygon, targetSR);

                                    var spatialFilter = new SpatialQueryFilter {
                                        WhereClause = "UPPER(ps) = 'S-101' AND (Shape IS NOT NULL)",
                                        FilterGeometry = queryPolygonProjected,
                                        SpatialRelationship = SpatialRelationship.Contains
                                    };

                                    Store((destination) => {
                                        featureClass.DeleteRows(spatialFilter);
                                    }, destination);
                                }

                                {   //  curve
                                    long[] hits = [];

                                    using (var featureClass = destination.OpenDataset<FeatureClass>(destination.GetName("curve"))) {
                                        var targetSR = featureClass.GetDefinition().GetSpatialReference();
                                        var queryPolygonProjected = (Polygon)GeometryEngine.Instance.Project(queryPolygon, targetSR);

                                        var spatialFilter = new SpatialQueryFilter {
                                            WhereClause = "UPPER(ps) = 'S-101' AND (Shape IS NOT NULL)",
                                            FilterGeometry = queryPolygonProjected,
                                            SpatialRelationship = SpatialRelationship.IndexIntersects
                                        };

                                        using (var cursor = featureClass.Search(spatialFilter, true)) {
                                            while (cursor.MoveNext()) {
                                                hits = [.. hits, cursor.Current.GetObjectID()];
                                            }
                                        }
                                    }

                                    long[] updated = [];
                                    long[] created = [];
                                    long[] deleted = [];

                                    Store((destination) => {
                                        using (var featureClass = destination.OpenDataset<FeatureClass>(destination.GetName("curve"))) {
                                            var targetSR = featureClass.GetDefinition().GetSpatialReference();
                                            var queryPolygonProjected = (Polygon)GeometryEngine.Instance.Project(queryPolygon, targetSR);

                                            using var insert = featureClass.CreateInsertCursor();

                                            using var buffer = featureClass.CreateRowBuffer();

                                            foreach (var objectid in hits) {
                                                using var cursor = featureClass.Search(new QueryFilter {
                                                    WhereClause = $"OBJECTID = {objectid}",
                                                }, false);

                                                cursor.MoveNext();

                                                using var feature = (Feature)cursor.Current;
                                                var shape = (Polyline)feature.GetShape();

                                                if (GeometryEngine.Instance.Disjoint(shape, queryPolygonProjected))
                                                    continue;

                                                if (GeometryEngine.Instance.Within(shape, queryPolygonProjected)) {
                                                    deleted = [.. deleted, objectid];
                                                }
                                                else if (GeometryEngine.Instance.Intersects(queryPolygonProjected, shape)) {
                                                    deleted = [.. deleted, objectid];
                                                    var difference = GeometryEngine.Instance.Difference(shape, queryPolygonProjected);

                                                    if (difference is Polyline polyline) {
                                                        //if (polyline.PartCount > 1) System.Diagnostics.Debugger.Break();

                                                        //using var buffer = featureClass.CreateRowBuffer(feature);
                                                        feature.Clone(buffer, ["shape"]);
                                                        buffer["shape"] = polyline;
                                                        var _ = insert.Insert(buffer);
                                                        created = [.. created, _];
                                                    }
                                                    else
                                                        System.Diagnostics.Debugger.Break();
                                                }
                                            }

                                            insert.Flush();

                                            if (deleted.Any()) {
                                                featureClass.DeleteRows(new QueryFilter {
                                                    WhereClause = $"OBJECTID IN ({string.Join(',', deleted)})",
                                                });
                                            }

                                            featureClass.DeleteRows(new SpatialQueryFilter {
                                                WhereClause = "UPPER(ps) = 'S-101' AND (Shape IS NOT NULL)",
                                                FilterGeometry = queryPolygonProjected,
                                                SpatialRelationship = SpatialRelationship.Contains
                                            });
                                        }
                                    }, destination);
                                }

                                {   //  surface
                                    long[] hits = [];
                                    using (var featureClass = destination.OpenDataset<FeatureClass>(destination.GetName("surface"))) {
                                        var targetSR = featureClass.GetDefinition().GetSpatialReference();
                                        var queryPolygonProjected = (Polygon)GeometryEngine.Instance.Project(queryPolygon, targetSR);

                                        var spatialFilter = new SpatialQueryFilter {
                                            WhereClause = "UPPER(ps) = 'S-101' AND (Shape IS NOT NULL)",
                                            FilterGeometry = queryPolygonProjected,
                                            SpatialRelationship = SpatialRelationship.IndexIntersects
                                        };

                                        using (var cursor = featureClass.Search(spatialFilter, true)) {
                                            while (cursor.MoveNext()) {
                                                hits = [.. hits, cursor.Current.GetObjectID()];
                                            }
                                        }
                                    }

                                    long[] updated = [];
                                    long[] created = [];
                                    long[] deleted = [];

                                    Store((destination) => {
                                        using (var featureClass = destination.OpenDataset<FeatureClass>(destination.GetName("surface"))) {
                                            var targetSR = featureClass.GetDefinition().GetSpatialReference();
                                            var queryPolygonProjected = (Polygon)GeometryEngine.Instance.Project(queryPolygon, targetSR);

                                            using var insert = featureClass.CreateInsertCursor();

                                            using var buffer = featureClass.CreateRowBuffer();

                                            foreach (var objectid in hits) {
                                                using var cursor = featureClass.Search(new QueryFilter {
                                                    WhereClause = $"OBJECTID = {objectid}",
                                                }, false);

                                                cursor.MoveNext();

                                                using var feature = (Feature)cursor.Current;
                                                var shape = (Polygon)feature.GetShape();

                                                if (GeometryEngine.Instance.Disjoint(shape, queryPolygonProjected))
                                                    continue;

                                                if (GeometryEngine.Instance.Within(shape, queryPolygonProjected)) {
                                                    deleted = [.. deleted, objectid];
                                                }
                                                else if (GeometryEngine.Instance.Intersects(queryPolygonProjected, shape)) {
                                                    deleted = [.. deleted, objectid];
                                                    var difference = GeometryEngine.Instance.Difference(shape, queryPolygonProjected);

                                                    if (difference is Polygon polygon) {
                                                        if (polygon.ExteriorRingCount > 1) {
                                                            Polygon[] polygons = [];
                                                            ReadOnlySegmentCollection[] segments = [polygon.Parts[0]];
                                                            for (int i = 1; i < polygon.PartCount; i++) {
                                                                var p = PolygonBuilderEx.CreatePolygon(polygon.Parts[i]);
                                                                if (p.Area < 0)
                                                                    segments = [.. segments, polygon.Parts[i]];
                                                                else {
                                                                    var _ = PolygonBuilderEx.CreatePolygon(segments);
                                                                    polygons = [.. polygons, _];
                                                                    segments = [polygon.Parts[i]];
                                                                }
                                                            }
                                                            if (segments.Any()) {
                                                                var _ = PolygonBuilderEx.CreatePolygon(segments);
                                                                polygons = [.. polygons, _];
                                                            }

                                                            //using var buffer = featureClass.CreateRowBuffer(feature);

                                                            for (int i = 0; i < polygons.Length; i++) {
                                                                feature.Clone(buffer, ["shape"]);
                                                                buffer["shape"] = polygons[i];
                                                                var _ = insert.Insert(buffer);
                                                                created = [.. created, _];
                                                            }
                                                        }
                                                        else {
                                                            //using var buffer = featureClass.CreateRowBuffer(feature);
                                                            feature.Clone(buffer, ["shape"]);
                                                            buffer["shape"] = polygon;
                                                            var _ = insert.Insert(buffer);
                                                            created = [.. created, _];
                                                        }
                                                    }
                                                }
                                            }

                                            insert.Flush();

                                            if (deleted.Any()) {
                                                featureClass.DeleteRows(new QueryFilter {
                                                    WhereClause = $"OBJECTID IN ({string.Join(',', deleted)})",
                                                });
                                            }

                                            featureClass.DeleteRows(new SpatialQueryFilter {
                                                WhereClause = "UPPER(ps) = 'S-101' AND (Shape IS NOT NULL)",
                                                FilterGeometry = queryPolygonProjected,
                                                SpatialRelationship = SpatialRelationship.Contains
                                            });
                                        }
                                    }, destination);
                                }
                            }
                        }
                    }
                }

                using (var destination = createTargetGeodatabase()) {
                    Logger.Current.Verbose("WhereClause: {whereclause}", QueryFilter.WhereClause);

                    using (Geodatabase source = createGeodatabase()) {
                        Logger.Current.Debug($"Loading subtypes codes to subtype name");
                        Subtypes.Initialize(source);

                        Logger.Current.Information($"Initializing SpatialRelationResolver");
                        SpatialRelationResolver.Initialize(source);

                        Logger.Current.Information($"Initializing SpatialAssociations");
                        SpatialAssociations.Initialize(source, QueryFilter);

                        Logger.Current.Information($"Initializing NauticalInformations");
                        NauticalInformations.Initialize(destination);

                        if (skinOfEarthOnly) {
                            Logger.Current.Information($"Skin of the earth");

                            var whereClause = QueryFilter.WhereClause.Clone();
                            QueryFilter.WhereClause = $"({whereClause}) and fcsubtype in (1,5,15)";
                            Store((destination) => S57_Depths(
                                "DepthsA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape), []), destination);

                            QueryFilter.WhereClause = $"({whereClause}) and fcsubtype in (5)";
                            Store((destination) => S57_NaturalFeatures(
                                "NaturalFeaturesA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);

                            QueryFilter.WhereClause = $"({whereClause}) and fcsubtype in (40,60,80)";
                            Store((destination) => S57_PortsAndServicesA(source, destination, QueryFilter), destination);

                            QueryFilter.WhereClause = $"({whereClause}) and fcsubtype in (40)";
                            Store((destination) => S57_Metadata(
                                "MetadataA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                destination,
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                        }
                        else {
                            Logger.Current.Debug($"Converting Metadata");
                            Store((destination) => S57_Metadata(
                                "MetadataA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                destination,
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_Metadata(
                                "MetadataP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                destination,
                                (buffer, shape) => SetShape(buffer, shape)), destination);


                            Logger.Current.Debug($"Converting Areas And Limits");
                            Store((destination) => S57_RegulatedAreasAndLimits(
                                "RegulatedAreasAndLimitsA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_RegulatedAreasAndLimits(
                                "RegulatedAreasAndLimitsL",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("curve")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_RegulatedAreasAndLimits(
                                "RegulatedAreasAndLimitsP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);


                            Logger.Current.Debug($"Converting Dangers");
                            Store((destination) => S57_Dangers(
                                "DangersA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_Dangers(
                                "DangersL",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("curve")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_Dangers(
                                "DangersP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);



                            Logger.Current.Debug($"Converting Natural Features");
                            Store((destination) => S57_NaturalFeatures(
                                "NaturalFeaturesA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_NaturalFeatures(
                                "NaturalFeaturesL",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("curve")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_NaturalFeatures(
                                "NaturalFeaturesP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);


                            Logger.Current.Debug($"Converting Cultural Features");
                            Store((destination) => S57_CulturalFeaturesA(source, destination, QueryFilter), destination);
                            Store((destination) => S57_CulturalFeaturesL(source, destination, QueryFilter), destination);
                            Store((destination) => S57_CulturalFeaturesP(source, destination, QueryFilter), destination);

                            informationBinding<SpatialAssociation>[] spatialQuality = [];
                            Store((destination) => {
                                spatialQuality = CreateAssociationSpatialQuality(destination);
                            }, destination);

                            Logger.Current.Debug($"Converting Contours");
                            Store((destination) => S57_Depths(
                                "DepthsL",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("curve")),
                                (buffer, shape) => SetShape(buffer, shape), spatialQuality), destination);


                            //Logger.Current.Information($"Converting S101_RecommendedTracksAndRoutes");
                            //Store(() => S101_RecommendedTracksAndRoutes(source, destination, QueryFilter));



                            Logger.Current.Debug($"Converting PortsAndServices");
                            Store((destination) => S57_PortsAndServicesA(source, destination, QueryFilter), destination);
                            Store((destination) => S57_PortsAndServicesL(source, destination, QueryFilter), destination);
                            Store((destination) => S57_PortsAndServicesP(source, destination, QueryFilter), destination);

                            Logger.Current.Debug($"Converting Soundings");
                            Store((destination) => S57_SoundingsP(source, destination, QueryFilter), destination);

                            Logger.Current.Debug($"Converting Tides And Variations");
                            Store((destination) => S57_TidesAndVariations(
                                "TidesAndVariationsA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_TidesAndVariations(
                                "TidesAndVariationsL",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("curve")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_TidesAndVariations(
                                "TidesAndVariationsP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);

                            Logger.Current.Debug($"Converting Seabeds");
                            Store((destination) => S57_Seabed(
                                "SeabedA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_Seabed(
                                "SeabedL",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("curve")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_Seabed(
                                "SeabedP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);

                            Logger.Current.Debug($"Converting CoastLines");
                            Store((destination) => S57_Coastline(
                                "CoastlineA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape), []), destination);
                            Store((destination) => S57_Coastline(
                                "CoastlineL",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("curve")),
                                (buffer, shape) => SetShape(buffer, shape), spatialQuality), destination);
                            Store((destination) => S57_Coastline(
                                "CoastlineP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                (buffer, shape) => SetShape(buffer, shape), []), destination);

                            Logger.Current.Debug($"Converting Depth Areas");
                            Store((destination) => S57_Depths(
                                "DepthsA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape), []), destination);


                            Logger.Current.Debug($"Converting Ice features");
                            Store((destination) => S57_IcefeaturesA(source, destination, QueryFilter), destination);

                            Logger.Current.Debug($"Converting Military Features");
                            Store((destination) => S57_MilitaryFeature(
                                "MilitaryFeaturesA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_MilitaryFeature(
                                "MilitaryFeaturesP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);



                            Logger.Current.Debug($"Converting Offshore Installations");
                            Store((destination) => S57_OffshoreInstallations(
                                "OffshoreInstallationsA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_OffshoreInstallations(
                                "OffshoreInstallationsL",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("curve")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_OffshoreInstallations(
                                "OffshoreInstallationsP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);

                            Logger.Current.Debug($"Converting Tracks And Routes");
                            Store((destination) => S57_TracksAndRoutes(
                                "TracksAndRoutesA",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("surface")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_TracksAndRoutes(
                                "TracksAndRoutesL",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("curve")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);
                            Store((destination) => S57_TracksAndRoutes(
                                "TracksAndRoutesP",
                                (tableName) => source.OpenDataset<FeatureClass>(source.GetName(tableName)),
                                QueryFilter,
                                () => destination.OpenDataset<FeatureClass>(destination.GetName("point")),
                                (buffer, shape) => SetShape(buffer, shape)), destination);

                            Logger.Current.Debug($"Converting Aids to Navigation");
                            Store((destination) => S57_AidsToNavigationP(source, destination, QueryFilter), destination);

                            Logger.Current.Debug($"Converting User Defined Features");
                            Store((destination) => S57_UserDefinedFeaturesP(source, destination, QueryFilter), destination);



                            Logger.Current.Debug($"Converting Note files");
                            Store((destination) => NauticalInformations.Instance.Flush(destination), destination);


                            //Store(() => FeatureRelations.Instance.CreateRelations(destination));
                        }
                        //#endif
                        //Logger.Current.Information($"Igniting afterburner");
                        //Afterburner.Initialize(destination);
                        //Afterburner.Instance.CutClosedRoadLines();

                        //using (var surface = destination.OpenDataset<FeatureClass>("surface")) {
                        //    var reader = new WKTReader();

                        //    using var search = surface.Search(null, true);
                        //    while (search.MoveNext()) {
                        //        var shape = (Polygon)((Feature)search.Current).GetShape();

                        //        if (shape.ExteriorRingCount > 1) System.Diagnostics.Debugger.Break();

                        //        string wkt = GeometryEngine.Instance.ExportToWKT(WktExportFlags.WktExportPolygon, shape);

                        //        var geometry = reader.Read(wkt);
                        //        if (!geometry.IsValid) System.Diagnostics.Debugger.Break();

                        //        //if(geometry is NetTopologySuite.Geometries.MultiPolygon multiPolygon) {
                        //        //    System.Diagnostics.Debugger.Break();
                        //        //}
                        //    }
                        //}
                    }
                }
            }

            //  TODO: M_NPUB
            using (var destination = createTargetGeodatabase()) {
                Logger.Current.Information($"Building M_NPUB");

                using var surface = destination.OpenDataset<FeatureClass>(destination.GetName("surface"));

            }

            //  Associations
            using (var destination = createTargetGeodatabase()) {
                Logger.Current.Information($"Building associations...");

                Dictionary<(Guid SRC_UID, string SRC_FC), (Guid DEST_UID, string DEST_FC, string DEST_SUB)[]> dictionary = [];

                string[] exclusing = ["TOPMAR_TOPMARK"];

                using (Geodatabase source = createGeodatabase()) {
                    using var plts_frel = source.OpenDataset<Table>(source.GetName("PLTS_FREL"));
                    using (var search = plts_frel.Search(new QueryFilter {
                        WhereClause = $"PLTS_COMP_SCALE >= {scalesCompilation.Min()} And PLTS_COMP_SCALE <= {scalesCompilation.Max()}",
                    })) {
                        while (search.MoveNext()) {
                            var rind = Convert.ToInt32(search.Current["RIND"]);

                            var src_uid = Guid.Parse(Convert.ToString(search.Current["SRC_UID"])!);
                            var src_fc = Convert.ToString(search.Current["SRC_FC"])!;

                            var dest_uid = Guid.Parse(Convert.ToString(search.Current["DEST_UID"])!);
                            var dest_fc = Convert.ToString(search.Current["DEST_FC"])!;
                            var dest_sub = Convert.ToString(search.Current["DEST_SUB"])!;

                            //if (Guid.Parse("{E00C2ACD-4063-4565-8511-22628246B2D1}").Equals(dest_uid))
                            //    System.Diagnostics.Debugger.Break();

                            if (exclusing.Contains(dest_sub.ToUpperInvariant())) continue;

                            if (rind == 2) {    //  Slave                                
                                if (!dictionary.ContainsKey(new(src_uid, src_fc)))
                                    dictionary.Add(new(src_uid, src_fc), []);
                                dictionary[new(src_uid, src_fc)] = [.. dictionary[new(src_uid, src_fc)], (dest_uid, dest_fc, dest_sub)];
                            }
                        }
                    }
                }

                //System.Diagnostics.Debugger.Break();                
                Store((d) => {
                    foreach (var e in dictionary) {
                        var src_uid = e.Key.SRC_UID;
                        var src_fc = e.Key.SRC_FC;

                        //if (src_uid.Equals(Guid.Parse("{22636a20-9b0a-4fae-848e-7853fb8e0ab1}"))) System.Diagnostics.Debugger.Break();

                        var src_type = src_fc[^1] switch {
                            'P' => "point",
                            'L' => "curve",
                            'A' => "surface",
                            _ => throw new InvalidCastException(),
                        };

                        if (!ConversionAnalytics.Instance.ExistOIDs(src_fc, src_uid)) {
                            Logger.Current.Error("GlobalId ({uuid}) not found in {tablename}", src_uid, src_fc);
                            continue;
                        }
                        string[] src_oids = ConversionAnalytics.Instance.GetOIDs(src_fc, src_uid);

                        //GlobalID = '{31798F82-F193-4BC9-971B-89277D870BA5}'

                        using var fc = d.OpenDataset<FeatureClass>(d.GetName(src_type));

                        //if (Guid.Parse("{E00C2ACD-4063-4565-8511-22628246B2D1}").Equals(Guid.Parse(src_oids[0])))
                        //    System.Diagnostics.Debugger.Break();

                        using (var src_update = fc.Search(new QueryFilter {
                            WhereClause = $"GlobalID = '{src_oids[0].ToUpperInvariant()}'",
                        }, false)) {
                            src_update.MoveNext();

                            var src_code = Convert.ToString(src_update.Current["code"]);
                            var src_featureType = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(src_update.Current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(src_code)).type);

                            var src_featureBindings = AttributeFlattenExtensions.UnflattenFeatureBindings(Convert.ToString(src_update.Current["featurebindings"]));
                            if (src_featureBindings.Any()) System.Diagnostics.Debugger.Break();

                            var src_definitions = src_featureType.GetFeatureBindingsDefinitions();

                            foreach (var i in e.Value) {
                                var dest_type = i.DEST_FC[^1] switch {
                                    'P' => "point",
                                    'L' => "curve",
                                    'A' => "surface",
                                    _ => throw new InvalidCastException(),
                                };
                                var dest_fc = fc;
                                if (src_type != dest_type) {
                                    dest_fc = d.OpenDataset<FeatureClass>(d.GetName(dest_type));
                                }

                                //if (Guid.Parse("{E00C2ACD-4063-4565-8511-22628246B2D1}").Equals(i.DEST_UID))
                                //    System.Diagnostics.Debugger.Break();

                                if (!ConversionAnalytics.Instance.ExistOIDs(i.DEST_FC, i.DEST_UID)) {
                                    Logger.Current.Error("GlobalId ({uuid}) not found in {tablename}", i.DEST_UID, i.DEST_FC);
                                    continue;
                                }

                                var dest_oids = ConversionAnalytics.Instance.GetOIDs(i.DEST_FC, i.DEST_UID).Distinct().ToArray();
                                if (dest_oids.Length > 1) System.Diagnostics.Debugger.Break();

                                using (var dest_update = dest_fc.Search(new QueryFilter {
                                    WhereClause = $"GlobalID = '{dest_oids[0].ToUpperInvariant()}'",
                                }, false)) {
                                    dest_update.MoveNext();

                                    var dest_code = Convert.ToString(dest_update.Current["code"]);
                                    var dest_featureType = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(dest_update.Current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(dest_code)).type);

                                    var dest_featureBindings = AttributeFlattenExtensions.UnflattenFeatureBindings(Convert.ToString(dest_update.Current["featurebindings"]));
                                    //if (dest_featureBindings.Any()) System.Diagnostics.Debugger.Break();

                                    var dest_definitions = dest_featureType.GetFeatureBindingsDefinitions();

                                    featureBindingDefinition? dest_def = null;
                                    featureBindingDefinition? src_def = null;

                                    //  DEST
                                    if (dest_definitions.Where(e => e.featureTypes.Contains(src_code)).Count() > 1) {
                                        Logger.Current.Error("Multiple definitions found: {code} {type} ({dest_oid})", src_code, S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(dest_code)).type, dest_oids[0].ToUpperInvariant());

                                        dest_def = dest_definitions.SingleOrDefault(e => e.featureTypes.Contains(src_code) && !e.roleType.Equals("association"));
                                    }
                                    else
                                        dest_def = dest_definitions.SingleOrDefault(e => e.featureTypes.Contains(src_code));

                                    if (dest_def is not null) {
                                        var dest_binding = dest_def.CreateInstance()!;

                                        if (!dest_featureBindings.Any(e => e.featureId == src_oids[0] && e.association?.S100FC_code == dest_binding.association?.S100FC_code)) {
                                            dest_binding.featureType = src_code;
                                            dest_binding.featureId = src_oids[0];
                                            dest_binding.Primitive = src_type switch {
                                                "point" => Primitives.point,
                                                "curve" => Primitives.curve,
                                                "surface" => Primitives.surface,
                                                _ => throw new InvalidCastException(),
                                            };
                                            dest_featureBindings = [.. dest_featureBindings, dest_binding];
                                        }
                                    }
                                    else {
                                        Logger.Current.Warning("Association not found: {src_code}|{src_uid} => {dest_code}|{dest_uid}", src_code, src_uid, dest_code, dest_oids[0]);
                                    }

                                    //  SRC
                                    if (src_definitions.Where(e => e.featureTypes.Contains(dest_code)).Count() > 1) {
                                        Logger.Current.Error("Multiple definitions found: {code} {type} ({src_oid})", dest_code, S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(src_code)).type, src_oids[0].ToUpperInvariant());

                                        src_def = src_definitions.SingleOrDefault(e => e.featureTypes.Contains(src_code) && !e.roleType.Equals(dest_def?.roleType));
                                    }
                                    else
                                        src_def = src_definitions.SingleOrDefault(e => e.featureTypes.Contains(dest_code));

                                    if (src_def is not null) {
                                        var src_binding = src_def.CreateInstance()!;

                                        if (!src_featureBindings.Any(e => e.featureId == dest_oids[0] && e.association?.S100FC_code == src_binding.association?.S100FC_code)) {
                                            src_binding.featureType = dest_code;
                                            src_binding.featureId = dest_oids[0];
                                            src_binding.Primitive = dest_type switch {
                                                "point" => Primitives.point,
                                                "curve" => Primitives.curve,
                                                "surface" => Primitives.surface,
                                                _ => throw new InvalidCastException(),
                                            };
                                            src_featureBindings = [.. src_featureBindings, src_binding];

                                            if (dest_featureType.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                                if (src_featureType.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                                    dest_featureType.RemoveAttribute(dest_featureType.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                                    if (src_featureType.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                                        var attributeBinding = src_featureType.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                                        dest_featureType.SetAttribute(attributeBinding);
                                                    }
                                                    dest_update.Current["attributebindings"] = dest_featureType.Flatten();
                                                }
                                            }
                                        }
                                    }
                                    else {
                                        Logger.Current.Warning("Association not found: {src_code}|{src_uid} => {dest_code}|{dest_uid}", src_code, src_uid, dest_code, dest_oids[0]);
                                    }

                                    dest_update.Current["featurebindings"] = dest_featureBindings.Flatten();
                                    dest_update.Current.Store();
                                }

                                if (src_type != dest_type) {
                                    dest_fc.Dispose();
                                }
                            }

                            src_update.Current["featurebindings"] = src_featureBindings.Flatten();
                            src_update.Current.Store();
                        }
                    }
                }, destination);
            }

            var regexTSS = new Regex(@"(^TSS )|(^Traffic Separation Scheme)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var regexDW = new Regex(@"(^DW )|(^Deep Water Route)", RegexOptions.IgnoreCase | RegexOptions.Singleline);


            //  Aggregations
            using (var destination = createTargetGeodatabase()) {
                Logger.Current.Information($"Building aggregations...");

                using var surface = destination.OpenDataset<FeatureClass>(destination.GetName("surface"));
                using var curve = destination.OpenDataset<FeatureClass>(destination.GetName("curve"));
                using var point = destination.OpenDataset<FeatureClass>(destination.GetName("point"));

                var aggregationTrafficSeparationScheme = TrafficSeparationScheme.featureBindingsDefinitions.Single(e => "TrafficSeparationSchemeAggregation".Equals(e.association) && "association".Equals(e.roleType));
                var aggregationDeepWaterRoute = DeepWaterRoute.featureBindingsDefinitions.Single(e => "DeepWaterRouteAggregation".Equals(e.association) && "association".Equals(e.roleType));
                var aggregationRangeSystem = RangeSystem.featureBindingsDefinitions.Single(e => "RangeSystemAggregation".Equals(e.association) && "association".Equals(e.roleType));

                Dictionary<Guid, (string OBJNAM, string NOBJNM)> collections = [];

                var trafficSeparationSchemeAggregations = new Dictionary<string, string[]>();
                var deepWaterRouteAggregations = new Dictionary<string, string[]>();
                var rangeSystemAggregations = new Dictionary<string, string[]>();

                (string code, string uid, FeatureType feature)[] features = [];

                using (Geodatabase source = createGeodatabase()) {
                    using var plts_collections = source.OpenDataset<Table>(source.GetName("PLTS_COLLECTIONS"));
                    using var plts_frel = source.OpenDataset<Table>(source.GetName("PLTS_FREL"));

                    using (var search = plts_collections.Search(new QueryFilter {
                        WhereClause = $"FCSubType = 1 AND (PLTS_COMP_SCALE >= {maximumDisplayScale} AND PLTS_COMP_SCALE < {minimumDisplayScale})",  //  C_AGGR_Aggregation
                    }, true)) {
                        while (search.MoveNext()) {
                            var current = search.Current;

                            var noid = Guid.Parse(Convert.ToString(current["NOID"])!);
                            var objnam = Convert.ToString(current["OBJNAM"]) ?? string.Empty;
                            var nobjnm = Convert.ToString(current["NOBJNM"]) ?? string.Empty;

                            collections.Add(noid, (objnam, nobjnm));
                        }
                    }

                    Guid[] used_dest_uids = [];
                    foreach (var c_aggr in collections) {
                        var key = $"{c_aggr.Key:B}".ToUpperInvariant();

                        string[] uids = [];

                        using (var search = plts_frel.Search(new QueryFilter {
                            WhereClause = $"upper(SRC_SUB) = 'C_AGGR_AGGREGATION' AND SRC_UID = '{key}'"
                        }, true)) {
                            while (search.MoveNext()) {
                                var current = search.Current;

                                var dest_fc = Convert.ToString(current["DEST_FC"])!;
                                var dest_uid = Guid.Parse(Convert.ToString(current["DEST_UID"])!);

                                if (!ConversionAnalytics.Instance.ExistOIDs(dest_fc, dest_uid)) {
                                    Logger.Current.Error("GlobalId ({uuid}) not found in {tablename}!", dest_uid, dest_fc);
                                    continue;
                                }

                                if (used_dest_uids.Contains(dest_uid)) {
                                    Logger.Current.Warning("GlobalID ({uuid}) used in multiple C_AGGR!", dest_uid);
                                    continue;
                                }
                                used_dest_uids = [.. used_dest_uids, dest_uid];

                                var dest_sub = Convert.ToString(current["DEST_SUB"])!;

                                //if ("SEAARE_SeaAreaNamedWaterArea".Equals(dest_sub, StringComparison.InvariantCultureIgnoreCase))
                                //    continue;

                                var oids = ConversionAnalytics.Instance.GetOIDs(dest_fc, dest_uid);

                                if (uids.ContainsAny(oids))
                                    System.Diagnostics.Debugger.Break();

                                uids = [.. uids, .. oids.Where(e => !e.Equals("ATTRIBUTE. NO NAME AVAILABLE", StringComparison.InvariantCultureIgnoreCase))];
                            }
                        }

                        var count = 0;
                        var trafficSeparationSchemeCount = 0;
                        var deepWaterRoutCount = 0;
                        var rangeSystemCount = 0;

                        string[] aggregationCodes = [];

                        string[] _uids = [];

                        (string code, string uid, Primitives primitive)[] aggr_uids = [];

                        FeatureClass[] featureClasses = [surface, curve, point];

                        //if (key.Equals("{AFFC90E6-BDCC-491F-8721-F70414504479}", StringComparison.CurrentCultureIgnoreCase)) System.Diagnostics.Debugger.Break();
                        //if (key.Equals("{2D5A8135-5E3F-4586-80E0-A8530BCF8243}", StringComparison.CurrentCultureIgnoreCase)) System.Diagnostics.Debugger.Break();


                        string[] mergedFeatureTypes = [
                            ..aggregationTrafficSeparationScheme.featureTypes,
                            ..aggregationDeepWaterRoute.featureTypes,
                            ..aggregationRangeSystem.featureTypes];

                        using (var search = surface.Search(new QueryFilter {
                            WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpperInvariant()}'"))})",
                            SubFields = "OBJECTID,GlobalID, code"
                        }, true)) {
                            while (search.MoveNext()) {
                                var current = (Feature)search.Current;

                                var name = current.UID();
                                var code = Convert.ToString(current["code"])!;

                                if (!mergedFeatureTypes.Contains(code)) continue;

                                count += 1;

                                aggregationCodes = [.. aggregationCodes, code];

                                trafficSeparationSchemeCount += aggregationTrafficSeparationScheme.featureTypes.Contains(code) ? 1 : 0;
                                deepWaterRoutCount += aggregationDeepWaterRoute.featureTypes.Contains(code) ? 1 : 0;
                                rangeSystemCount += aggregationRangeSystem.featureTypes.Contains(code) ? 1 : 0;

                                _uids = [.. _uids, $"{search.Current.GetGlobalID():B}".ToUpperInvariant()];

                                if (!features.Any(e => e.uid.Equals(name)))
                                    features = [.. features, (code, name, AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type))];

                                aggr_uids = [.. aggr_uids, (code, name, Primitives.surface)];
                            }
                        }

                        using (var search = curve.Search(new QueryFilter {
                            WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpperInvariant()}'"))})",
                            SubFields = "OBJECTID,GlobalID, code"
                        }, true)) {
                            while (search.MoveNext()) {
                                var current = (Feature)search.Current;

                                var name = current.UID();
                                var code = Convert.ToString(current["code"])!;

                                if (!mergedFeatureTypes.Contains(code)) continue;

                                count += 1;

                                aggregationCodes = [.. aggregationCodes, code];

                                trafficSeparationSchemeCount += aggregationTrafficSeparationScheme.featureTypes.Contains(code) ? 1 : 0;
                                deepWaterRoutCount += aggregationDeepWaterRoute.featureTypes.Contains(code) ? 1 : 0;
                                rangeSystemCount += aggregationRangeSystem.featureTypes.Contains(code) ? 1 : 0;

                                _uids = [.. _uids, $"{search.Current.GetGlobalID():B}".ToUpperInvariant()];

                                if (!features.Any(e => e.uid.Equals(name)))
                                    features = [.. features, (code, name, AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type))];

                                aggr_uids = [.. aggr_uids, (code, name, Primitives.curve)];
                            }
                        }

                        using (var search = point.Search(new QueryFilter {
                            WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpperInvariant()}'"))})",
                            SubFields = "OBJECTID,GlobalID, code"
                        }, true)) {
                            while (search.MoveNext()) {
                                var current = (Feature)search.Current;

                                var name = current.UID();
                                var code = Convert.ToString(current["code"])!;

                                if (!mergedFeatureTypes.Contains(code)) continue;

                                count += 1;

                                aggregationCodes = [.. aggregationCodes, code];

                                trafficSeparationSchemeCount += aggregationTrafficSeparationScheme.featureTypes.Contains(code) ? 1 : 0;
                                deepWaterRoutCount += aggregationDeepWaterRoute.featureTypes.Contains(code) ? 1 : 0;
                                rangeSystemCount += aggregationRangeSystem.featureTypes.Contains(code) ? 1 : 0;

                                _uids = [.. _uids, $"{search.Current.GetGlobalID():B}".ToUpperInvariant()];

                                if (!features.Any(e => e.uid.Equals(name)))
                                    features = [.. features, (code, name, AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type))];

                                aggr_uids = [.. aggr_uids, (code, name, Primitives.point)];
                            }
                        }

                        if (count == 0)
                            continue;

                        var _deepWaterRouteAggregations = aggr_uids.Where(e => aggregationDeepWaterRoute.featureTypes.Contains(e.code));
                        if (_deepWaterRouteAggregations.Any() && !_deepWaterRouteAggregations.All(e => e.primitive == Primitives.point)) {
                            deepWaterRouteAggregations.Add(key, [.. _deepWaterRouteAggregations.Select(e => e.uid)]);

                            aggr_uids = [.. aggr_uids.Where(e => !_deepWaterRouteAggregations.Select(e => e.uid).Contains(e.uid))];
                        }

                        var _trafficSeparationSchemeAggregations = aggr_uids.Where(e => aggregationTrafficSeparationScheme.featureTypes.Contains(e.code));
                        if (_trafficSeparationSchemeAggregations.Any() && !_trafficSeparationSchemeAggregations.All(e => e.primitive == Primitives.point)) {
                            trafficSeparationSchemeAggregations.Add(key, [.. _trafficSeparationSchemeAggregations.Select(e => e.uid)]);

                            aggr_uids = [.. aggr_uids.Where(e => !_trafficSeparationSchemeAggregations.Select(e => e.uid).Contains(e.uid))];
                        }

                        var _rangeSystemAggregations = aggr_uids.Where(e => aggregationRangeSystem.featureTypes.Contains(e.code));
                        if (_rangeSystemAggregations.Any() && !_rangeSystemAggregations.All(e => e.primitive == Primitives.point)) {                            
                            rangeSystemAggregations.Add(key, [.. _rangeSystemAggregations.Select(e => e.uid)]);

                            aggr_uids = [.. aggr_uids.Where(e => !_rangeSystemAggregations.Select(e => e.uid).Contains(e.uid))];
                        }

                        if (aggr_uids.Any() && !aggr_uids.All(e => e.primitive == Primitives.point))
                            System.Diagnostics.Debugger.Break();
                    }
                }

                (Dictionary<string, string[]> dictionary, Func<FeatureType> create, Func<string, string, FeatureType, featureBinding[]> theComponent, Func<string, FeatureType, Feature, featureBinding[]> theCollection)[] aggregations = [
                        (trafficSeparationSchemeAggregations, () => {
                            return new TrafficSeparationScheme();
                        },
                            (code,uid,feature)=>{
                                if (aggregationTrafficSeparationScheme.featureTypes.Contains(code)) {
                                    return [new featureBinding {
                                            roleType = "association",
                                            role = "theComponent",
                                            association = new association{
                                                S100FC_code = nameof(TrafficSeparationSchemeAggregation),
                                            },
                                            featureType = code,
                                            featureId = uid,
                                            Primitive = Primitives.surface,
                                    }];
                                }
                                return [];
                            },
                            (featureId,instance,current)=>{
                                var code = Convert.ToString(current["code"]);

                                featureBinding[] featureBindings =[];

                                var aidsToNavigationAssociations = DeepWaterRoute.featureBindingsDefinitions.Single(e => "AidsToNavigationAssociation".Equals(e.association) && "association".Equals(e.roleType));

                                var primitive = current.GetShape().GeometryType switch {
                                                    GeometryType.Point => Primitives.point,
                                                    GeometryType.Multipoint => Primitives.pointSet,
                                                    GeometryType.Polyline => Primitives.curve,
                                                    GeometryType.Polygon => Primitives.surface,
                                                    _ => throw new InvalidOperationException(),
                                                };

                                if(primitive== Primitives.point)
                                    return featureBindings;

                                if (aidsToNavigationAssociations.featureTypes.Contains(code)) {
                                    featureBindings = [.. featureBindings, new featureBinding {
                                        roleType = "aggregation",
                                        role = "theCollection",
                                        association = new association {
                                            S100FC_code = nameof(AidsToNavigationAssociation),
                                        },
                                        featureType = instance.S100FC_code,
                                        featureId = featureId,
                                        Primitive = Primitives.point,
                                    }];
                                }
                                else if (aggregationTrafficSeparationScheme.featureTypes.Contains(code)) {
                                    featureBindings = [.. featureBindings, new featureBinding {
                                        roleType = "aggregation",
                                        role = "theCollection",
                                        association = new association {
                                            S100FC_code = nameof(TrafficSeparationSchemeAggregation),
                                        },
                                        featureType = instance.S100FC_code,
                                        featureId = featureId,
                                        Primitive = primitive,
                                    }];
                                }

                                var _ = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type);

                                if (_.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                    if (instance.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                        _.RemoveAttribute(_.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                        if (instance.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                            var attributeBinding = _.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                            _.SetAttribute(attributeBinding);
                                        }
                                        current["attributebindings"] = _.Flatten();
                                    }
                                }

                                return featureBindings;
                            }
                        ),
                        (deepWaterRouteAggregations,() => {
                            return new DeepWaterRoute();
                        }, (code,uid,feature)=>{
                            if (aggregationDeepWaterRoute.featureTypes.Contains(code)) {
                                return [new featureBinding {
                                    roleType = "association",
                                    role = "theComponent",
                                    association = new association{
                                        S100FC_code = nameof(DeepWaterRouteAggregation),
                                    },
                                    featureType = code,
                                    featureId = uid,
                                    Primitive = Primitives.surface,
                                }];
                            }
                            return [];
                        }, (featureId,instance,current)=>{
                            var code = Convert.ToString(current["code"]);

                            featureBinding[] featureBindings =[];

                            var aidsToNavigationAssociations = DeepWaterRoute.featureBindingsDefinitions.Single(e => "AidsToNavigationAssociation".Equals(e.association) && "association".Equals(e.roleType));

                            var primitive = current.GetShape().GeometryType switch {
                                                GeometryType.Point => Primitives.point,
                                                GeometryType.Multipoint => Primitives.pointSet,
                                                GeometryType.Polyline => Primitives.curve,
                                                GeometryType.Polygon => Primitives.surface,
                                                _ => throw new InvalidOperationException(),
                                            };

                            if(primitive== Primitives.point)
                                return featureBindings;

                            if (aidsToNavigationAssociations.featureTypes.Contains(code)) {
                                featureBindings = [.. featureBindings, new featureBinding {
                                    roleType = "aggregation",
                                    role = "theCollection",
                                    association = new association {
                                        S100FC_code = nameof(AidsToNavigationAssociation),
                                    },
                                    featureType = instance.S100FC_code,
                                    featureId = featureId,
                                    Primitive = Primitives.point,
                                }];
                            }
                            else if (aggregationDeepWaterRoute.featureTypes.Contains(code)) {
                                featureBindings = [.. featureBindings, new featureBinding {
                                    roleType = "aggregation",
                                    role = "theCollection",
                                    association = new association {
                                        S100FC_code = nameof(DeepWaterRouteAggregation),
                                    },
                                    featureType = instance.S100FC_code,
                                    featureId = featureId,
                                    Primitive = primitive,
                                }];
                            }

                            var _ = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type);

                            if (_.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                if (instance.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                    _.RemoveAttribute(_.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                    if (instance.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                        var attributeBinding = _.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                        _.SetAttribute(attributeBinding);
                                    }
                                    current["attributebindings"] = _.Flatten();
                                }
                            }

                            return featureBindings;
                        }),
                        (rangeSystemAggregations,() => {
                            return new RangeSystem();
                        }, (code,uid,feature)=>{
                            if (aggregationRangeSystem.featureTypes.Contains(code)) {
                                return [new featureBinding {
                                    roleType = "association",
                                    role = "theComponent",
                                    association = new association{
                                        S100FC_code = nameof(RangeSystemAggregation),
                                    },
                                    featureType = code,
                                    featureId = uid,
                                    Primitive = Primitives.surface,
                                }];
                            }
                            return [];
                        }, (featureId,instance,current)=>{
                            var code = Convert.ToString(current["code"]);

                            featureBinding[] featureBindings =[];

                            var primitive = current.GetShape().GeometryType switch {
                                                GeometryType.Point => Primitives.point,
                                                GeometryType.Multipoint => Primitives.pointSet,
                                                GeometryType.Polyline => Primitives.curve,
                                                GeometryType.Polygon => Primitives.surface,
                                                _ => throw new InvalidOperationException(),
                                            };

                            if(primitive== Primitives.point)
                                return featureBindings;

                            if (aggregationRangeSystem.featureTypes.Contains(code)) {
                                featureBindings = [.. featureBindings, new featureBinding {
                                    roleType = "aggregation",
                                    role = "theCollection",
                                    association = new association {
                                        S100FC_code = nameof(RangeSystemAggregation),
                                    },
                                    featureType = instance.S100FC_code,
                                    featureId = featureId,
                                    Primitive = primitive,
                                }];
                            }

                            var _ = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type);

                            if (_.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                if (instance.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                    _.RemoveAttribute(_.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                    if (instance.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                        var attributeBinding = _.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                        _.SetAttribute(attributeBinding);
                                    }
                                    current["attributebindings"] = _.Flatten();
                                }
                            }

                            return featureBindings;
                        }),
                    ];

                foreach (var e in aggregations) {
                    (string code, string uid, FeatureType feature, int compilationScale, Polygon polygon, string aggregate)[] surfaceParts = [];
                    (string code, string uid, FeatureType feature, int compilationScale, Polyline polyline, string aggregate)[] curveParts = [];

                    foreach (var aggregate in e.dictionary) {
                        using (var search = surface.Search(new QueryFilter {
                            WhereClause = $"GlobalID In ({string.Join(',', aggregate.Value.Select(e => $"'{e}'".ToUpperInvariant()))})",
                        }, true)) {
                            while (search.MoveNext()) {
                                var featuretype = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(search.Current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(Convert.ToString(search.Current["code"]))).type);

                                var uid = $"{search.Current.GetGlobalID():B}".ToUpperInvariant();

                                if (surfaceParts.Any(e => e.uid.Equals(uid)))
                                    System.Diagnostics.Debugger.Break();

                                surfaceParts = [.. surfaceParts, (Convert.ToString(search.Current["code"])!, uid, featuretype, Convert.ToInt32(search.Current["compilationscale"]), (Polygon)(((Feature)search.Current).GetShape().Clone()), aggregate.Key)];
                            }
                        }

                        using (var search = curve.Search(new QueryFilter {
                            WhereClause = $"GlobalID In ({string.Join(',', aggregate.Value.Select(e => $"'{e}'".ToUpperInvariant()))})",
                        }, true)) {
                            while (search.MoveNext()) {
                                var featuretype = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(search.Current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(Convert.ToString(search.Current["code"]))).type);

                                var uid = $"{search.Current.GetGlobalID():B}".ToUpperInvariant();

                                if (curveParts.Any(e => e.uid.Equals(uid)))
                                    System.Diagnostics.Debugger.Break();

                                //var shape = (Polyline)((Feature)search.Current).GetShape();
                                //if (shape.ToNetTopologySuite().ToText().Equals("LINESTRING (11.03649999999999 55.32049999999998, 11.036670000000015 55.31416999999999)"))
                                //    System.Diagnostics.Debugger.Break();

                                curveParts = [.. curveParts, (Convert.ToString(search.Current["code"])!, uid, featuretype, Convert.ToInt32(search.Current["compilationscale"]), (Polyline)(((Feature)search.Current).GetShape().Clone()), aggregate.Key)];
                            }
                        }
                    }

                    void UpdateBindings(FeatureType instance, featureBinding[] featureBindings, Row featureN) {
                        var featureId = featureN.UID();

                        if (featureBindings.Any()) {
                            featureN["featureBindings"] = featureBindings.Flatten();
                            featureN.Store();

                            using (var search = point.CreateUpdateCursor(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', featureBindings.Select(e => $"'{e.featureId}'"))})"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var code = Convert.ToString(search.Current["code"])!;

                                    var json = search.Current.IsNull("featureBindings") ? "{}" : Convert.ToString(search.Current["featureBindings"])!;
                                    var _ = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                    if (_ is null)
                                        _ = [];

                                    _ = e.theCollection(featureId, instance, (Feature)search.Current);

                                    search.Current["featureBindings"] = _.Flatten();
                                    search.Update(search.Current);
                                }
                            }

                            using (var search = curve.CreateUpdateCursor(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', featureBindings.Select(e => $"'{e.featureId}'"))})"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var code = Convert.ToString(search.Current["code"])!;

                                    var json = search.Current.IsNull("featureBindings") ? "{}" : Convert.ToString(search.Current["featureBindings"])!;
                                    var _ = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                    if (_ is null)
                                        _ = [];

                                    _ = e.theCollection(featureId, instance, (Feature)search.Current);

                                    search.Current["featureBindings"] = _.Flatten();
                                    search.Update(search.Current);
                                }
                            }

                            using (var search = surface.CreateUpdateCursor(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', featureBindings.Select(e => $"'{e.featureId}'"))})"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var code = Convert.ToString(search.Current["code"])!;

                                    var json = search.Current.IsNull("featureBindings") ? "{}" : Convert.ToString(search.Current["featureBindings"])!;
                                    var _ = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                    if (_ is null)
                                        _ = [];

                                    _ = e.theCollection(featureId, instance, (Feature)search.Current);

                                    search.Current["featureBindings"] = _.Flatten();
                                    search.Update(search.Current);
                                }
                            }
                        }
                    }

                    featureName[] GetFeatureNames(FeatureType instance, IEnumerable<KeyValuePair<Guid, (string OBJNAM, string NOBJNM)>> names) {
                        Func<string, string?> reges = instance switch {
                            TrafficSeparationScheme => (value) => {
                                return regexTSS.Replace(value, string.Empty)?.Trim();
                            },
                            DeepWaterRoute => (value) => {
                                return regexDW.Replace(value, string.Empty)?.Trim();
                            },
                            _ => (value) => {
                                return value.Trim();
                            }
                        };

                        featureName[] featureNames = [];

                        var _objnam = names.DistinctBy(e => e.Value.OBJNAM);
                        foreach (var c in _objnam) {
                            if (!string.IsNullOrEmpty(c.Value.OBJNAM) && !"-32767".Equals(c.Value.OBJNAM)) {
                                featureNames = [.. featureNames, new featureName {
                                            name = reges(c.Value.OBJNAM),
                                            language = "eng",
                                            nameUsage = featureNames.Length==0 ? 1 : 2,
                                        }];
                            }
                        }

                        var _nobjnm = names.DistinctBy(e => e.Value.NOBJNM);
                        foreach (var c in _nobjnm) {
                            if (!string.IsNullOrEmpty(c.Value.NOBJNM) && !"-32767".Equals(c.Value.NOBJNM)) {
                                featureNames = [.. featureNames, new featureName {
                                            name = reges(c.Value.OBJNAM),
                                            language = "dan",
                                            nameUsage = 2,
                                        }];
                            }
                        }

                        return featureNames;
                    }

                    foreach (var layer in surfaceParts.GroupBy(e => e.compilationScale)) {
                        //var seaAreaNamedWaterAreas = layer.Where(e => e.code.Equals("SeaAreaNamedWaterArea"));
                        var unionConnectedPolygons = GeometryUnion.UnionConnectedPolygons([.. layer.Select(e => (e.uid, e.polygon))]);

                        foreach (var union in unionConnectedPolygons) {
                            var searchValues = new HashSet<string>(union.Keys, StringComparer.CurrentCultureIgnoreCase);
                            var filtered = e.dictionary
                                .Where(entry => searchValues.IsSupersetOf(entry.Value))
                                .ToDictionary(entry => entry.Key, entry => entry.Value, e.dictionary.Comparer);

                            var instance = e.create();

                            featureName[] featureNames = GetFeatureNames(instance, collections.Where(e => filtered.Keys.Contains($"{e.Key:B}".ToUpperInvariant())));

                            if (featureNames.Any()) {
                                if (instance.attributeBindingsCatalogue.Any(e => e.attribute.Equals("featureName")))
                                    instance.SetAttribute("featureName", featureNames);
                            }

                            using var buffer = surface.CreateRowBuffer();
                            buffer["ps"] = ps101;

                            buffer["code"] = instance.GetType().Name;
                            buffer["attributebindings"] = instance.Flatten();
                            buffer["featureBindings"] = "{}";
                            buffer["informationbindings"] = "{}";
                            buffer["compilationscale"] = optimumDisplayScaleConverter(layer.First().compilationScale) ?? 10000000;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            SetShape(buffer, union.Polygon);

                            var featureN = surface.CreateRow(buffer);
                            var featureId = featureN.UID();

                            var aggregates = surfaceParts.Where(e => union.Keys.Contains(e.uid)).Select(e => e.aggregate).Distinct();

                            var keys = e.dictionary.Where(e => aggregates.Contains(e.Key)).SelectMany(e => e.Value).Distinct();

                            featureBinding[] featureBindings = [];
                            foreach (var p in keys) {
                                var _ = features.Single(e => e.uid.Equals(p, StringComparison.CurrentCultureIgnoreCase));
                                featureBindings = [.. featureBindings, .. e.theComponent(_.code, _.uid, _.feature)];
                            }

                            UpdateBindings(instance, featureBindings, featureN);
                        }
                    }

                    //if (!surfaceParts.Any()) 
                    {
                        string[] used = [];

                        //foreach (var layer in curveParts.GroupBy(e => e.compilationScale)) {
                        foreach (var layer in curveParts.GroupBy(e => e.aggregate)) {
                            var unionConnectedPolylines = GeometryUnion.UnionConnectedPolylines([.. layer.Select(e => (e.uid, e.polyline))], 0.0000001);

                            foreach (var union in unionConnectedPolylines) {
                                if (used.ContainsAny(union.Keys))
                                    System.Diagnostics.Debugger.Break();
                                used = [.. used, .. union.Keys];

                                var searchValues = new HashSet<string>(union.Keys, StringComparer.CurrentCultureIgnoreCase);
                                var filtered = e.dictionary
                                    .Where(entry => searchValues.IsSupersetOf(entry.Value))
                                    .ToDictionary(entry => entry.Key, entry => entry.Value, e.dictionary.Comparer);

                                var instance = e.create();

                                featureName[] featureNames = GetFeatureNames(instance, collections.Where(e => filtered.Keys.Contains($"{e.Key:B}".ToUpperInvariant())));

                                if (featureNames.Any()) {
                                    if (instance.attributeBindingsCatalogue.Any(e => e.attribute.Equals("featureName")))
                                        instance.SetAttribute("featureName", featureNames);
                                }

                                using var buffer = curve.CreateRowBuffer();
                                buffer["ps"] = ps101;

                                buffer["code"] = instance.GetType().Name;
                                buffer["attributebindings"] = instance.Flatten();
                                buffer["featureBindings"] = "{}";
                                buffer["informationbindings"] = "{}";
                                buffer["compilationscale"] = optimumDisplayScaleConverter(layer.First().compilationScale) ?? 10000000;
                                buffer["sourceIdentifier"] = instance.sourceIdentifier;
                                SetShape(buffer, union.Polyline);

                                var featureN = curve.CreateRow(buffer);
                                var featureId = featureN.UID();

                                var aggregates = curveParts.Where(e => union.Keys.Contains(e.uid)).Select(e => e.aggregate).Distinct();

                                var keys = e.dictionary.Where(e => aggregates.Contains(e.Key)).SelectMany(e => e.Value).Distinct();

                                featureBinding[] featureBindings = [];
                                foreach (var p in union.Keys) {
                                    var _ = features.Single(e => e.uid.Equals(p, StringComparison.CurrentCultureIgnoreCase));
                                    featureBindings = [.. featureBindings, .. e.theComponent(_.code, _.uid, _.feature)];
                                }

                                UpdateBindings(instance, featureBindings, featureN);
                            }
                        }
                    }
                }
            }

            goto bridges;

            //  Aggregations
            using (var destination = createTargetGeodatabase()) {
                Logger.Current.Information($"Building aggregations...");

                using var surface = destination.OpenDataset<FeatureClass>(destination.GetName("surface"));
                using var curve = destination.OpenDataset<FeatureClass>(destination.GetName("curve"));
                using var point = destination.OpenDataset<FeatureClass>(destination.GetName("point"));

                var aggregationTrafficSeparationScheme = TrafficSeparationScheme.featureBindingsDefinitions.Single(e => "TrafficSeparationSchemeAggregation".Equals(e.association) && "association".Equals(e.roleType));
                var aggregationDeepWaterRoute = DeepWaterRoute.featureBindingsDefinitions.Single(e => "DeepWaterRouteAggregation".Equals(e.association) && "association".Equals(e.roleType));
                var aggregationRangeSystemAggregation = RangeSystem.featureBindingsDefinitions.Single(e => "RangeSystemAggregation".Equals(e.association) && "association".Equals(e.roleType));

                //string[] tss_uids = [];

                string[] tss_uids = [];
                string[] dw_uids = [];
                string[] rss_uids = [];

                var dictionary = new Dictionary<string, string[]>();

                Dictionary<Guid, (string OBJNAM, string NOBJNM)> collections = [];

                using (Geodatabase source = createGeodatabase()) {

                    using var plts_collections = source.OpenDataset<Table>(source.GetName("PLTS_COLLECTIONS"));
                    using var plts_frel = source.OpenDataset<Table>(source.GetName("PLTS_FREL"));

                    using (var search = plts_collections.Search(new QueryFilter {
                        WhereClause = $"FCSubType = 1 AND (PLTS_COMP_SCALE >= {maximumDisplayScale} AND PLTS_COMP_SCALE < {minimumDisplayScale})",  //  C_AGGR_Aggregation
                    }, true)) {
                        while (search.MoveNext()) {
                            var current = search.Current;

                            var noid = Guid.Parse(Convert.ToString(current["NOID"])!);
                            var objnam = Convert.ToString(current["OBJNAM"]) ?? string.Empty;
                            var nobjnm = Convert.ToString(current["NOBJNM"]) ?? string.Empty;

                            collections.Add(noid, (objnam, nobjnm));
                        }
                    }

                    foreach (var c_aggr in collections) {
                        var key = $"{c_aggr.Key:B}".ToUpperInvariant();

                        string[] uids = [];

                        using (var search = plts_frel.Search(new QueryFilter {
                            WhereClause = $"upper(SRC_SUB) = 'C_AGGR_AGGREGATION' AND SRC_UID = '{key}'"
                        }, true)) {
                            while (search.MoveNext()) {
                                var current = search.Current;

                                var dest_fc = Convert.ToString(current["DEST_FC"])!;
                                var dest_uid = Guid.Parse(Convert.ToString(current["DEST_UID"])!);

                                if (!ConversionAnalytics.Instance.ExistOIDs(dest_fc, dest_uid)) {
                                    Logger.Current.Error("GlobalId ({uuid}) not found in {tablename}", dest_uid, dest_fc);
                                    continue;
                                }

                                var dest_sub = Convert.ToString(current["DEST_SUB"])!;

                                if ("SEAARE_SeaAreaNamedWaterArea".Equals(dest_sub, StringComparison.InvariantCultureIgnoreCase))
                                    continue;

                                var oids = ConversionAnalytics.Instance.GetOIDs(dest_fc, dest_uid);

                                uids = [.. uids, .. oids.Where(e => !e.Equals("ATTRIBUTE. NO NAME AVAILABLE", StringComparison.InvariantCultureIgnoreCase))];
                            }
                        }

                        var count = 0;
                        var trafficSeparationSchemeCount = 0;
                        var deepWaterRoutCount = 0;
                        var rangeSystemCount = 0;

                        string[] aggregationCodes = [];

                        string[] _uids = [];

                        FeatureClass[] featureClasses = [surface, curve, point];

                        //if (key.Equals("{AFFC90E6-BDCC-491F-8721-F70414504479}", StringComparison.CurrentCultureIgnoreCase)) System.Diagnostics.Debugger.Break();

                        string[] mergedFeatureTypes = [
                            ..aggregationTrafficSeparationScheme.featureTypes,
                            ..aggregationDeepWaterRoute.featureTypes,
                            ..aggregationRangeSystemAggregation.featureTypes];

                        using (var search = surface.Search(new QueryFilter {
                            WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpperInvariant()}'"))})",
                            SubFields = "OBJECTID,GlobalID, code"
                        }, true)) {
                            while (search.MoveNext()) {
                                var current = (Feature)search.Current;

                                var name = current.UID();
                                var code = Convert.ToString(current["code"])!;

                                if (!mergedFeatureTypes.Contains(code)) continue;

                                count += 1;

                                aggregationCodes = [.. aggregationCodes, code];

                                trafficSeparationSchemeCount += aggregationTrafficSeparationScheme.featureTypes.Contains(code) ? 1 : 0;
                                deepWaterRoutCount += aggregationDeepWaterRoute.featureTypes.Contains(code) ? 1 : 0;
                                rangeSystemCount += aggregationRangeSystemAggregation.featureTypes.Contains(code) ? 1 : 0;

                                _uids = [.. _uids, $"{search.Current.GetGlobalID():B}".ToUpperInvariant()];

                                if (!dictionary.ContainsKey(key))
                                    dictionary.Add(key, []);
                                dictionary[key] = [.. dictionary[key], $"{search.Current.GetGlobalID():B}".ToUpperInvariant()];
                            }
                        }

                        using (var search = curve.Search(new QueryFilter {
                            WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpperInvariant()}'"))})",
                            SubFields = "OBJECTID,GlobalID, code"
                        }, true)) {
                            while (search.MoveNext()) {
                                var current = (Feature)search.Current;

                                var name = current.UID();
                                var code = Convert.ToString(current["code"])!;

                                if (!mergedFeatureTypes.Contains(code)) continue;

                                count += 1;

                                aggregationCodes = [.. aggregationCodes, code];

                                trafficSeparationSchemeCount += aggregationTrafficSeparationScheme.featureTypes.Contains(code) ? 1 : 0;
                                deepWaterRoutCount += aggregationDeepWaterRoute.featureTypes.Contains(code) ? 1 : 0;
                                rangeSystemCount += aggregationRangeSystemAggregation.featureTypes.Contains(code) ? 1 : 0;

                                _uids = [.. _uids, $"{search.Current.GetGlobalID():B}".ToUpperInvariant()];

                                if (!dictionary.ContainsKey(key))
                                    dictionary.Add(key, []);
                                dictionary[key] = [.. dictionary[key], $"{search.Current.GetGlobalID():B}".ToUpperInvariant()];
                            }
                        }

                        using (var search = point.Search(new QueryFilter {
                            WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpperInvariant()}'"))})",
                            SubFields = "OBJECTID,GlobalID, code"
                        }, true)) {
                            while (search.MoveNext()) {
                                var current = (Feature)search.Current;

                                var name = current.UID();
                                var code = Convert.ToString(current["code"])!;

                                if (!mergedFeatureTypes.Contains(code)) continue;

                                count += 1;

                                aggregationCodes = [.. aggregationCodes, code];

                                trafficSeparationSchemeCount += aggregationTrafficSeparationScheme.featureTypes.Contains(code) ? 1 : 0;
                                deepWaterRoutCount += aggregationDeepWaterRoute.featureTypes.Contains(code) ? 1 : 0;
                                rangeSystemCount += aggregationRangeSystemAggregation.featureTypes.Contains(code) ? 1 : 0;

                                _uids = [.. _uids, $"{search.Current.GetGlobalID():B}".ToUpperInvariant()];

                                if (!dictionary.ContainsKey(key))
                                    dictionary.Add(key, []);
                                dictionary[key] = [.. dictionary[key], $"{search.Current.GetGlobalID():B}".ToUpperInvariant()];
                            }
                        }

                        if (count == deepWaterRoutCount) {
                            dw_uids = [.. dw_uids, .. _uids];
                        }
                        else if (count == trafficSeparationSchemeCount) {
                            tss_uids = [.. tss_uids, .. _uids];
                        }
                        else if (count == rangeSystemCount) {
                            rss_uids = [.. rss_uids, .. _uids];
                        }
                        else
                            System.Diagnostics.Debugger.Break();
                    }
                }

            ;
                //var featuretypes = TrafficSeparationScheme.featureBindingsDefinitions.Single(e => e.association.Equals("TrafficSeparationSchemeAggregation") && e.roleType.Equals("association")).featureTypes;

                (string code, string uid, FeatureType feature, int compilationScale, Polygon polygon)[] partsTSS = [];
                (string code, string uid, FeatureType feature, int compilationScale, Polygon polygon)[] partsDW = [];
                (string code, string uid, FeatureType feature, int compilationScale, Polygon polygon)[] partsRSS = [];

                using (var search = surface.Search(new QueryFilter {
                    WhereClause = $"GlobalID In ({string.Join(',', tss_uids.Select(e => $"'{e}'".ToUpperInvariant()))})",
                }, true)) {
                    while (search.MoveNext()) {
                        var featuretype = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(search.Current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(Convert.ToString(search.Current["code"]))).type);

                        partsTSS = [.. partsTSS, (Convert.ToString(search.Current["code"])!, $"{search.Current.GetGlobalID():B}".ToUpperInvariant(), featuretype, Convert.ToInt32(search.Current["compilationscale"]), (Polygon)(((Feature)search.Current).GetShape().Clone()))];
                    }
                }

                using (var search = surface.Search(new QueryFilter {
                    WhereClause = $"GlobalID In ({string.Join(',', dw_uids.Select(e => $"'{e}'".ToUpperInvariant()))})",
                }, true)) {
                    while (search.MoveNext()) {
                        var featuretype = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(search.Current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(Convert.ToString(search.Current["code"]))).type);

                        partsDW = [.. partsDW, (Convert.ToString(search.Current["code"])!, $"{search.Current.GetGlobalID():B}".ToUpperInvariant(), featuretype, Convert.ToInt32(search.Current["compilationscale"]), (Polygon)(((Feature)search.Current).GetShape().Clone()))];
                    }
                }

                using (var search = surface.Search(new QueryFilter {
                    WhereClause = $"GlobalID In ({string.Join(',', rss_uids.Select(e => $"'{e}'".ToUpperInvariant()))})",
                }, true)) {
                    while (search.MoveNext()) {
                        var featuretype = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(search.Current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(Convert.ToString(search.Current["code"]))).type);

                        partsRSS = [.. partsRSS, (Convert.ToString(search.Current["code"])!, $"{search.Current.GetGlobalID():B}".ToUpperInvariant(), featuretype, Convert.ToInt32(search.Current["compilationscale"]), (Polygon)(((Feature)search.Current).GetShape().Clone()))];
                    }
                }


                //System.Diagnostics.Debugger.Break();

                ((string code, string uid, FeatureType feature, int compilationScale, Polygon polygon)[] parts, Func<FeatureType> create, Func<string, string, FeatureType, featureBinding[]> theComponent, Func<string, FeatureType, Feature, featureBinding[]> theCollection)[] build = [
                    (partsTSS, () => {
                            return new TrafficSeparationScheme();
                        },
                        (code,uid,feature)=>{
                            if (aggregationTrafficSeparationScheme.featureTypes.Contains(code)) {
                                return [new featureBinding {
                                        roleType = "association",
                                        role = "theComponent",
                                        association = new association{
                                            S100FC_code = nameof(TrafficSeparationSchemeAggregation),
                                        },
                                        featureType = code,
                                        featureId = uid,
                                        Primitive = Primitives.surface,
                                }];
                            }
                            return [];
                        },
                        (featureId,instance,current)=>{
                            var code = Convert.ToString(current["code"]);

                            featureBinding[] featureBindings =[];

                            var aidsToNavigationAssociations = DeepWaterRoute.featureBindingsDefinitions.Single(e => "AidsToNavigationAssociation".Equals(e.association) && "association".Equals(e.roleType));

                            var primitive = current.GetShape().GeometryType switch {
                                                GeometryType.Point => Primitives.point,
                                                GeometryType.Multipoint => Primitives.pointSet,
                                                GeometryType.Polyline => Primitives.curve,
                                                GeometryType.Polygon => Primitives.surface,
                                                _ => throw new InvalidOperationException(),
                                            };

                            if (aidsToNavigationAssociations.featureTypes.Contains(code)) {
                                featureBindings = [.. featureBindings, new featureBinding {
                                    roleType = "aggregation",
                                    role = "theCollection",
                                    association = new association {
                                        S100FC_code = nameof(AidsToNavigationAssociation),
                                    },
                                    featureType = nameof(TrafficSeparationScheme),
                                    featureId = featureId,
                                    Primitive = Primitives.point,
                                }];
                            }
                            else if (aggregationTrafficSeparationScheme.featureTypes.Contains(code)) {
                                featureBindings = [.. featureBindings, new featureBinding {
                                    roleType = "aggregation",
                                    role = "theCollection",
                                    association = new association {
                                        S100FC_code = nameof(TrafficSeparationSchemeAggregation),
                                    },
                                    featureType = nameof(TrafficSeparationScheme),
                                    featureId = featureId,
                                    Primitive = primitive,
                                }];
                            }

                            var _ = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type);

                            if (_.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                if (instance.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                    _.RemoveAttribute(_.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                    if (instance.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                        var attributeBinding = _.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                        _.SetAttribute(attributeBinding);
                                    }
                                    current["attributebindings"] = _.Flatten();
                                }
                            }

                            return featureBindings;
                        }
                    ),
                    (partsDW, () => {
                            return new DeepWaterRoute();
                        },
                        (code,uid,feature)=>{
                            if (aggregationDeepWaterRoute.featureTypes.Contains(code)) {
                                return [new featureBinding {
                                        roleType = "association",
                                        role = "theComponent",
                                        association = new association{
                                            S100FC_code = nameof(DeepWaterRouteAggregation),
                                        },
                                        featureType = code,
                                        featureId = uid,
                                        Primitive = Primitives.surface,
                                }];
                            }
                            return [];
                        },
                        (featureId,instance,current)=>{
                            var code = Convert.ToString(current["code"]);

                            featureBinding[] featureBindings =[];

                            var aidsToNavigationAssociations = DeepWaterRoute.featureBindingsDefinitions.Single(e => "AidsToNavigationAssociation".Equals(e.association) && "association".Equals(e.roleType));

                            var primitive = current.GetShape().GeometryType switch {
                                                GeometryType.Point => Primitives.point,
                                                GeometryType.Multipoint => Primitives.pointSet,
                                                GeometryType.Polyline => Primitives.curve,
                                                GeometryType.Polygon => Primitives.surface,
                                                _ => throw new InvalidOperationException(),
                                            };

                            if (aidsToNavigationAssociations.featureTypes.Contains(code)) {
                                featureBindings = [.. featureBindings, new featureBinding {
                                    roleType = "aggregation",
                                    role = "theCollection",
                                    association = new association {
                                        S100FC_code = nameof(AidsToNavigationAssociation),
                                    },
                                    featureType = nameof(TrafficSeparationScheme),
                                    featureId = featureId,
                                    Primitive = Primitives.point,
                                }];
                            }
                            else if (aggregationDeepWaterRoute.featureTypes.Contains(code)) {
                                featureBindings = [.. featureBindings, new featureBinding {
                                    roleType = "aggregation",
                                    role = "theCollection",
                                    association = new association {
                                        S100FC_code = nameof(DeepWaterRouteAggregation),
                                    },
                                    featureType = nameof(DeepWaterRoute),
                                    featureId = featureId,
                                    Primitive = primitive,
                                }];
                            }

                            var _ = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type);

                            if (_.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                if (instance.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                    _.RemoveAttribute(_.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                    if (instance.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                        var attributeBinding = _.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                        _.SetAttribute(attributeBinding);
                                    }
                                    current["attributebindings"] = _.Flatten();
                                }
                            }

                            return featureBindings;
                        }
                    ),
                    (partsRSS, () => {
                            return new RangeSystem();
                        },
                        (code,uid,feature)=>{
                            if (aggregationRangeSystemAggregation.featureTypes.Contains(code)) {
                                return [new featureBinding {
                                        roleType = "association",
                                        role = "theComponent",
                                        association = new association{
                                            S100FC_code = nameof(RangeSystemAggregation),
                                        },
                                        featureType = code,
                                        featureId = uid,
                                        Primitive = Primitives.surface,
                                }];
                            }
                            return [];
                        },
                        (featureId,instance,current)=>{
                            var code = Convert.ToString(current["code"]);

                            featureBinding[] featureBindings =[];

                            var primitive = current.GetShape().GeometryType switch {
                                                GeometryType.Point => Primitives.point,
                                                GeometryType.Multipoint => Primitives.pointSet,
                                                GeometryType.Polyline => Primitives.curve,
                                                GeometryType.Polygon => Primitives.surface,
                                                _ => throw new InvalidOperationException(),
                                            };

                            if (aggregationDeepWaterRoute.featureTypes.Contains(code)) {
                                featureBindings = [.. featureBindings, new featureBinding {
                                    roleType = "aggregation",
                                    role = "theCollection",
                                    association = new association {
                                        S100FC_code = nameof(RangeSystemAggregation),
                                    },
                                    featureType = nameof(RangeSystem),
                                    featureId = featureId,
                                    Primitive = primitive,
                                }];
                            }

                            var _ = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type);

                            if (_.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                if (instance.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                    _.RemoveAttribute(_.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                    if (instance.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                        var attributeBinding = _.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                        _.SetAttribute(attributeBinding);
                                    }
                                    current["attributebindings"] = _.Flatten();
                                }
                            }

                            return featureBindings;
                        }
                    ),
                ];

                foreach (var e in build) {
                    foreach (var layer in e.parts.GroupBy(e => e.compilationScale)) {
                        //var seaAreaNamedWaterAreas = layer.Where(e => e.code.Equals("SeaAreaNamedWaterArea"));

                        foreach (var tss in GeometryUnion.UnionConnectedPolygons([.. layer.Select(e => (e.uid, e.polygon))])) {
                            var searchValues = new HashSet<string>(tss.Keys, StringComparer.CurrentCultureIgnoreCase);
                            var filtered = dictionary
                                .Where(entry => searchValues.IsSupersetOf(entry.Value))
                                .ToDictionary(entry => entry.Key, entry => entry.Value, dictionary.Comparer);

                            var instance = e.create();

                            var reges = instance switch {
                                TrafficSeparationScheme => regexTSS,
                                DeepWaterRoute => regexDW,
                                _ => new Regex(""),
                            };

                            featureName[] featureNames = [];

                            var _objnam = collections.Where(e => filtered.Keys.Contains($"{e.Key:B}".ToUpperInvariant())).DistinctBy(e => e.Value.OBJNAM);
                            foreach (var c in _objnam) {
                                if (!string.IsNullOrEmpty(c.Value.OBJNAM) && !"-32767".Equals(c.Value.OBJNAM)) {
                                    featureNames = [.. featureNames, new featureName {
                                            name = reges.Replace(c.Value.OBJNAM, string.Empty)?.Trim(),
                                            language = "eng",
                                            nameUsage = featureNames.Length==0 ? 1 : 2,
                                        }];
                                }
                            }

                            var _nobjnm = collections.Where(e => filtered.Keys.Contains($"{e.Key:B}".ToUpperInvariant())).DistinctBy(e => e.Value.NOBJNM);
                            foreach (var c in _nobjnm) {
                                if (!string.IsNullOrEmpty(c.Value.NOBJNM) && !"-32767".Equals(c.Value.NOBJNM)) {
                                    featureNames = [.. featureNames, new featureName {
                                            name = reges.Replace(c.Value.OBJNAM, string.Empty)?.Trim(),
                                            language = "dan",
                                            nameUsage = 2,
                                        }];
                                }
                            }

                            if (featureNames.Any()) {
                                if (instance.attributeBindingsCatalogue.Any(e => e.attribute.Equals("featureName")))
                                    instance.SetAttribute("featureName", featureNames);
                            }

                            using var buffer = surface.CreateRowBuffer();
                            buffer["ps"] = ps101;

                            buffer["code"] = instance.GetType().Name;
                            buffer["attributebindings"] = instance.Flatten();
                            buffer["featureBindings"] = "{}";   // featureBindings.Flatten();
                            buffer["informationbindings"] = "{}";
                            buffer["compilationscale"] = optimumDisplayScaleConverter(layer.First().compilationScale) ?? 10000000;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            SetShape(buffer, tss.Polygon);

                            var featureN = surface.CreateRow(buffer);
                            var featureId = featureN.UID();

                            featureBinding[] featureBindings = [];
                            foreach (var p in e.parts.Where(e => tss.Keys.Contains(e.uid))) {
                                featureBindings = [.. featureBindings, .. e.theComponent(p.code, p.uid, p.feature)];
                            }
                            if (featureBindings.Any()) {
                                featureN["featureBindings"] = featureBindings.Flatten();
                                featureN.Store();


                                using (var search = point.CreateUpdateCursor(new QueryFilter {
                                    WhereClause = $"GlobalID IN ({string.Join(',', featureBindings.Select(e => $"'{e.featureId}'"))})"
                                }, true)) {
                                    while (search.MoveNext()) {
                                        var code = Convert.ToString(search.Current["code"])!;

                                        var json = search.Current.IsNull("featureBindings") ? "{}" : Convert.ToString(search.Current["featureBindings"])!;
                                        var _ = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                        if (_ is null)
                                            _ = [];

                                        _ = e.theCollection(featureId, instance, (Feature)search.Current);

                                        search.Current["featureBindings"] = _.Flatten();
                                        search.Update(search.Current);
                                    }
                                }

                                using (var search = curve.CreateUpdateCursor(new QueryFilter {
                                    WhereClause = $"GlobalID IN ({string.Join(',', featureBindings.Select(e => $"'{e.featureId}'"))})"
                                }, true)) {
                                    while (search.MoveNext()) {
                                        var code = Convert.ToString(search.Current["code"])!;

                                        var json = search.Current.IsNull("featureBindings") ? "{}" : Convert.ToString(search.Current["featureBindings"])!;
                                        var _ = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                        if (_ is null)
                                            _ = [];

                                        _ = e.theCollection(featureId, instance, (Feature)search.Current);

                                        search.Current["featureBindings"] = _.Flatten();
                                        search.Update(search.Current);
                                    }
                                }

                                using (var search = surface.CreateUpdateCursor(new QueryFilter {
                                    WhereClause = $"GlobalID IN ({string.Join(',', featureBindings.Select(e => $"'{e.featureId}'"))})"
                                }, true)) {
                                    while (search.MoveNext()) {
                                        var code = Convert.ToString(search.Current["code"])!;

                                        var json = search.Current.IsNull("featureBindings") ? "{}" : Convert.ToString(search.Current["featureBindings"])!;
                                        var _ = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                        if (_ is null)
                                            _ = [];

                                        _ = e.theCollection(featureId, instance, (Feature)search.Current);

                                        search.Current["featureBindings"] = _.Flatten();
                                        search.Update(search.Current);
                                    }
                                }
                            }
                        }
                    }
                }

            }

#if null
            //  Aggregations
            using (var destination = createTargetGeodatabase()) {
                Logger.Current.Information($"Building aggregations...");

                using (Geodatabase source = createGeodatabase()) {
                    Dictionary<Guid, (string OBJNAM, string NOBJNM)> collections = [];

                    using var naturalFeaturesA = source.OpenDataset<FeatureClass>(source.GetName("NaturalFeaturesA"));

                    // naturalFeaturesA: FCSubType = 25 SEAARE_SeaAreaNamedWaterArea

                    using var plts_collections = source.OpenDataset<Table>(source.GetName("PLTS_COLLECTIONS"));
                    using var plts_frel = source.OpenDataset<Table>(source.GetName("PLTS_FREL"));

                    using (var search = plts_collections.Search(new QueryFilter {
                        WhereClause = $"FCSubType = 1 AND (PLTS_COMP_SCALE >= {maximumDisplayScale} AND PLTS_COMP_SCALE < {minimumDisplayScale})",  //  C_AGGR_Aggregation
                    }, true)) {
                        while (search.MoveNext()) {
                            var current = search.Current;

                            var noid = Guid.Parse(Convert.ToString(current["NOID"])!);
                            var objnam = Convert.ToString(current["OBJNAM"]) ?? string.Empty;
                            var nobjnm = Convert.ToString(current["NOBJNM"]) ?? string.Empty;

                            collections.Add(noid, (objnam, nobjnm));
                        }
                    }

                    string[] errors = [];

                    foreach (var c_aggr in collections) {
                        Store((d) => {
                            using var point = d.OpenDataset<FeatureClass>(d.GetName("point"));
                            using var curve = d.OpenDataset<FeatureClass>(d.GetName("curve"));
                            using var surface = d.OpenDataset<FeatureClass>(d.GetName("surface"));
                            using var featuretype = d.OpenDataset<Table>(d.GetName("featuretype"));

                            var key = $"{c_aggr.Key:B}".ToUpperInvariant();

                            //if("{87C714D0-C410-410B-950F-85D5CD1BCF8C}".Equals(key)) System.Diagnostics.Debugger.Break();

                            var aggregationTrafficSeparationScheme = TrafficSeparationScheme.featureBindingsDefinitions.Single(e => "TrafficSeparationSchemeAggregation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationDeepWaterRoute = DeepWaterRoute.featureBindingsDefinitions.Single(e => "DeepWaterRouteAggregation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationRangeSystemAggregation = RangeSystem.featureBindingsDefinitions.Single(e => "RangeSystemAggregation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationFairwayAggregation = FairwaySystem.featureBindingsDefinitions.Single(e => "FairwayAggregation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationRoofedStructureAggregation = StructureOverNavigableWater.featureBindingsDefinitions.Single(e => "RoofedStructureAggregation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationMooringTrotAggregation = MooringTrot.featureBindingsDefinitions.Single(e => "MooringTrotAggregation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationTwoWayRouteAggregation = TwoWayRoute.featureBindingsDefinitions.Single(e => "TwoWayRouteAggregation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationCautionAreaAssociation = CautionArea.featureBindingsDefinitions.Single(e => "CautionAreaAssociation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationASLAggregation = ArchipelagicSeaLane.featureBindingsDefinitions.Single(e => "ASLAggregation".Equals(e.association) && "association".Equals(e.roleType));
                            //var aggregationAidsToNavigationAssociation = .featureBindingsDefinitions.Single(e => "AidsToNavigationAssociation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationPilotageDistrictAssociation = PilotageDistrict.featureBindingsDefinitions.Single(e => "PilotageDistrictAssociation".Equals(e.association) && "association".Equals(e.roleType));
                            var aggregationIslandAggregation = IslandGroup.featureBindingsDefinitions.Single(e => "IslandAggregation".Equals(e.association) && "association".Equals(e.roleType));

                            string[] uids = [];

                            using (var search = plts_frel.Search(new QueryFilter {
                                WhereClause = $"upper(SRC_SUB) = 'C_AGGR_AGGREGATION' AND SRC_UID = '{key}'"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var current = search.Current;

                                    var dest_fc = Convert.ToString(current["DEST_FC"])!;
                                    var dest_uid = Guid.Parse(Convert.ToString(current["DEST_UID"])!);

                                    if (!ConversionAnalytics.Instance.ExistOIDs(dest_fc, dest_uid)) {
                                        Logger.Current.Error("GlobalId ({uuid}) not found in {tablename}", dest_uid, dest_fc);
                                        continue;
                                    }

                                    var oids = ConversionAnalytics.Instance.GetOIDs(dest_fc, dest_uid);

                                    uids = [.. uids, .. oids.Where(e => !e.Equals("ATTRIBUTE. NO NAME AVAILABLE", StringComparison.InvariantCultureIgnoreCase))];
                                }
                            }

                            if (!uids.Any()) System.Diagnostics.Debugger.Break();

                            var isTrafficSeparationScheme = false;
                            var isDeepWaterRoute = false;
                            var isRangeSystemAggregation = false;
                            var isFairwayAggregation = false;
                            var isRoofedStructureAggregation = false;
                            var isMooringTrotAggregation = false;
                            var isTwoWayRouteAggregation = false;
                            var isCautionAreaAssociation = false;
                            var isASLAggregation = false;
                            var isPilotageDistrictAssociation = false;
                            var isIslandAggregation = false;

                            string[] aggregationCodes = [];

                            using (var search = curve.Search(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpper()}'"))})",
                                SubFields = "OBJECTID,GlobalID, code"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var current = (Feature)search.Current;

                                    var name = current.UID();
                                    var code = Convert.ToString(current["code"])!;

                                    aggregationCodes = [.. aggregationCodes, code];

                                    isTrafficSeparationScheme |= aggregationTrafficSeparationScheme.featureTypes.Contains(code);
                                    isDeepWaterRoute |= aggregationDeepWaterRoute.featureTypes.Contains(code);
                                    isRangeSystemAggregation |= aggregationRangeSystemAggregation.featureTypes.Contains(code);
                                    isFairwayAggregation |= aggregationFairwayAggregation.featureTypes.Contains(code);
                                    isRoofedStructureAggregation |= aggregationRoofedStructureAggregation.featureTypes.Contains(code);
                                    isMooringTrotAggregation |= aggregationMooringTrotAggregation.featureTypes.Contains(code);
                                    isTwoWayRouteAggregation |= aggregationTwoWayRouteAggregation.featureTypes.Contains(code);
                                    isCautionAreaAssociation |= aggregationCautionAreaAssociation.featureTypes.Contains(code);
                                    isASLAggregation |= aggregationASLAggregation.featureTypes.Contains(code);
                                    isPilotageDistrictAssociation |= aggregationPilotageDistrictAssociation.featureTypes.Contains(code);
                                    isIslandAggregation |= aggregationIslandAggregation.featureTypes.Contains(code);
                                }
                            }

                            using (var search = surface.Search(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpper()}'"))})",
                                SubFields = "OBJECTID,GlobalID, code"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var current = (Feature)search.Current;

                                    var name = current.UID();
                                    var code = Convert.ToString(current["code"])!;

                                    aggregationCodes = [.. aggregationCodes, code];

                                    isTrafficSeparationScheme |= aggregationTrafficSeparationScheme.featureTypes.Contains(code);
                                    isDeepWaterRoute |= aggregationDeepWaterRoute.featureTypes.Contains(code);
                                    isRangeSystemAggregation |= aggregationRangeSystemAggregation.featureTypes.Contains(code);
                                    isFairwayAggregation |= aggregationFairwayAggregation.featureTypes.Contains(code);
                                    isRoofedStructureAggregation |= aggregationRoofedStructureAggregation.featureTypes.Contains(code);
                                    isMooringTrotAggregation |= aggregationMooringTrotAggregation.featureTypes.Contains(code);
                                    isTwoWayRouteAggregation |= aggregationTwoWayRouteAggregation.featureTypes.Contains(code);
                                    isCautionAreaAssociation |= aggregationCautionAreaAssociation.featureTypes.Contains(code);
                                    isASLAggregation |= aggregationASLAggregation.featureTypes.Contains(code);
                                    isPilotageDistrictAssociation |= aggregationPilotageDistrictAssociation.featureTypes.Contains(code);
                                    isIslandAggregation |= aggregationIslandAggregation.featureTypes.Contains(code);
                                }
                            }

                            using (var search = point.Search(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpper()}'"))})",
                                SubFields = "OBJECTID,GlobalID, code"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var current = (Feature)search.Current;

                                    var name = current.UID();
                                    var code = Convert.ToString(current["code"])!;

                                    aggregationCodes = [.. aggregationCodes, code];

                                    isTrafficSeparationScheme |= aggregationTrafficSeparationScheme.featureTypes.Contains(code);
                                    isDeepWaterRoute |= aggregationDeepWaterRoute.featureTypes.Contains(code);
                                    isRangeSystemAggregation |= aggregationRangeSystemAggregation.featureTypes.Contains(code);
                                    isFairwayAggregation |= aggregationFairwayAggregation.featureTypes.Contains(code);
                                    isRoofedStructureAggregation |= aggregationRoofedStructureAggregation.featureTypes.Contains(code);
                                    isMooringTrotAggregation |= aggregationMooringTrotAggregation.featureTypes.Contains(code);
                                    isTwoWayRouteAggregation |= aggregationTwoWayRouteAggregation.featureTypes.Contains(code);
                                    isCautionAreaAssociation |= aggregationCautionAreaAssociation.featureTypes.Contains(code);
                                    isASLAggregation |= aggregationASLAggregation.featureTypes.Contains(code);
                                    isPilotageDistrictAssociation |= aggregationPilotageDistrictAssociation.featureTypes.Contains(code);
                                    isIslandAggregation |= aggregationIslandAggregation.featureTypes.Contains(code);
                                }
                            }

                            aggregationCodes = [.. aggregationCodes.Distinct()];

                            S100FC.FeatureType? instance = null;

                            Func<Feature, featureBinding[], featureBinding[]> callbackFeatureBindings = (current, featureBindings) => {
                                return featureBindings;
                            };

                            Func<string, Row, featureBinding[], featureBinding[]> callbackUpdate = (featureId, current, featureBindings) => {
                                return featureBindings;
                            };

                            if (isTwoWayRouteAggregation)
                                ;

                            if (isDeepWaterRoute && !isTrafficSeparationScheme) {
                                return;
                                //Logger.Current.Information($"DeepWaterRouteAggregation: {key} ({string.Join(',', aggregationCodes)})");

                                var deepWaterRoute = new DeepWaterRoute();
                                instance = deepWaterRoute;

                                var aidsToNavigationAssociations = DeepWaterRoute.featureBindingsDefinitions.Single(e => "AidsToNavigationAssociation".Equals(e.association) && "association".Equals(e.roleType));

                                Primitives primitive = Primitives.noGeometry;

                                callbackFeatureBindings = (current, featureBindings) => {
                                    var name = current.UID();
                                    var code = Convert.ToString(current["code"]);

                                    if ("SeaAreaNamedWaterArea".Equals(code)) {
                                        var seaAreaNamedWaterArea = AttributeFlattenExtensions.UnflattenFeatureType<SeaAreaNamedWaterArea>(Convert.ToString(current["attributebindings"])!);

                                        if (seaAreaNamedWaterArea.featureName.Any()) {
                                            deepWaterRoute.featureName = [];
                                            foreach (var e in seaAreaNamedWaterArea.featureName) {
                                                deepWaterRoute.featureName = [.. deepWaterRoute.featureName, new featureName {
                                                    name = regexTss.Replace(e.name!, string.Empty),
                                                    language=e.language,
                                                    nameUsage = e.nameUsage,
                                                }];
                                            }

                                            primitive = current.GetShape().GeometryType switch {
                                                GeometryType.Point => Primitives.point,
                                                GeometryType.Multipoint => Primitives.pointSet,
                                                GeometryType.Polyline => Primitives.curve,
                                                GeometryType.Polygon => Primitives.surface,
                                                _ => throw new InvalidOperationException(),
                                            };
                                        }
                                    }

                                    if (aggregationDeepWaterRoute.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                             roleType = "association",
                                             role = "theComponent",
                                             association = new association{
                                                 S100FC_code = nameof(DeepWaterRouteAggregation),
                                             },
                                             featureType = code,
                                             featureId = name,
                                             Primitive = Primitives.surface,
                                        }];
                                    }

                                    if (aidsToNavigationAssociations.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                             roleType = "association",
                                             role = "theComponent",
                                             association = new association{
                                                 S100FC_code = nameof(AidsToNavigationAssociation),
                                             },
                                             featureType = code,
                                             featureId = name,
                                             Primitive = Primitives.point,
                                        }];
                                    }

                                    return featureBindings;
                                };

                                callbackUpdate = (featureId, current, featureBindings) => {
                                    var code = Convert.ToString(current["code"]);

                                    if (aidsToNavigationAssociations.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                            roleType = "aggregation",
                                            role = "theCollection",
                                            association = new association {
                                                S100FC_code = nameof(AidsToNavigationAssociation),
                                            },
                                            featureType = nameof(TrafficSeparationScheme),
                                            featureId = featureId,
                                            Primitive = primitive,
                                        }];
                                    }
                                    else if (aggregationDeepWaterRoute.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                            roleType = "aggregation",
                                            role = "theCollection",
                                            association = new association {
                                                S100FC_code = nameof(DeepWaterRouteAggregation),
                                            },
                                            featureType = nameof(DeepWaterRoute),
                                            featureId = featureId,
                                            Primitive = primitive,
                                        }];
                                    }

                                    var _ = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type);

                                    if (_.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                        if (instance.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                            _.RemoveAttribute(_.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                            if (instance.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                                var attributeBinding = _.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                                _.SetAttribute(attributeBinding);
                                            }
                                            current["attributebindings"] = _.Flatten();
                                        }
                                    }

                                    return featureBindings;
                                };

                            }
                            else if (isTwoWayRouteAggregation) {
                                Logger.Current.Information($"TwoWayRouteAggregation: {key} ({string.Join(',', aggregationCodes)})");
                                return;
                            }
                            else if (isFairwayAggregation) {
                                Logger.Current.Information($"FairwayAggregation: {key} ({string.Join(',', aggregationCodes)})");
                                return;
                            }
                            else if (isRangeSystemAggregation) {
                                //Logger.Current.Information($"RangeSystemAggregation: {key} ({string.Join(',', aggregationCodes)})");

                                var rangeSystem = new RangeSystem();
                                instance = rangeSystem;

                                Primitives primitive = Primitives.noGeometry;

                                callbackFeatureBindings = (current, featureBindings) => {
                                    var name = current.UID();
                                    var code = Convert.ToString(current["code"]);

                                    if ("SeaAreaNamedWaterArea".Equals(code)) {
                                        var seaAreaNamedWaterArea = AttributeFlattenExtensions.UnflattenFeatureType<SeaAreaNamedWaterArea>(Convert.ToString(current["attributebindings"])!);

                                        if (seaAreaNamedWaterArea.featureName.Any()) {
                                            rangeSystem.featureName = [];
                                            foreach (var e in seaAreaNamedWaterArea.featureName) {
                                                rangeSystem.featureName = [.. rangeSystem.featureName, new featureName {
                                                    name = regexTss.Replace(e.name!, string.Empty),
                                                    language=e.language,
                                                    nameUsage = e.nameUsage,
                                                }];
                                            }

                                            primitive = current.GetShape().GeometryType switch {
                                                GeometryType.Point => Primitives.point,
                                                GeometryType.Multipoint => Primitives.pointSet,
                                                GeometryType.Polyline => Primitives.curve,
                                                GeometryType.Polygon => Primitives.surface,
                                                _ => throw new InvalidOperationException(),
                                            };
                                        }
                                    }

                                    if (aggregationRangeSystemAggregation.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                             roleType = "association",
                                             role = "theComponent",
                                             association = new association{
                                                 S100FC_code = nameof(RangeSystemAggregation),
                                             },
                                             featureType = code,
                                             featureId = name,
                                             Primitive = Primitives.surface,
                                        }];
                                    }

                                    return featureBindings;
                                };

                                callbackUpdate = (featureId, current, featureBindings) => {
                                    var code = Convert.ToString(current["code"]);

                                    if (aggregationDeepWaterRoute.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                            roleType = "aggregation",
                                            role = "theCollection",
                                            association = new association {
                                                S100FC_code = nameof(RangeSystemAggregation),
                                            },
                                            featureType = nameof(RangeSystem),
                                            featureId = featureId,
                                            Primitive = primitive,
                                        }];
                                    }

                                    var _ = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type);

                                    if (_.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                        if (instance.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                            _.RemoveAttribute(_.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                            if (instance.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                                var attributeBinding = _.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                                _.SetAttribute(attributeBinding);
                                            }
                                            current["attributebindings"] = _.Flatten();
                                        }
                                    }

                                    return featureBindings;
                                };

                            }
                            else if (isTrafficSeparationScheme) {
                                return;


                                //Logger.Current.Information($"TrafficSeparationSchemeAggregation: {key} ({string.Join(',', aggregationCodes)})");

                                var trafficSeparationScheme = new TrafficSeparationScheme();
                                instance = trafficSeparationScheme;

                                var aidsToNavigationAssociations = TrafficSeparationScheme.featureBindingsDefinitions.Single(e => "AidsToNavigationAssociation".Equals(e.association) && "association".Equals(e.roleType));

                                Primitives primitive = Primitives.noGeometry;

                                callbackFeatureBindings = (current, featureBindings) => {
                                    var name = current.UID();
                                    var code = Convert.ToString(current["code"]);

                                    if ("SeaAreaNamedWaterArea".Equals(code)) {
                                        var seaAreaNamedWaterArea = AttributeFlattenExtensions.UnflattenFeatureType<SeaAreaNamedWaterArea>(Convert.ToString(current["attributebindings"])!);

                                        if (seaAreaNamedWaterArea.featureName.Any()) {
                                            trafficSeparationScheme.featureName = [];
                                            foreach (var e in seaAreaNamedWaterArea.featureName) {
                                                trafficSeparationScheme.featureName = [.. trafficSeparationScheme.featureName, new featureName {
                                                    name = regexTss.Replace(e.name!, string.Empty),
                                                    language=e.language,
                                                    nameUsage = e.nameUsage,
                                                }];
                                            }

                                            primitive = current.GetShape().GeometryType switch {
                                                GeometryType.Point => Primitives.point,
                                                GeometryType.Multipoint => Primitives.pointSet,
                                                GeometryType.Polyline => Primitives.curve,
                                                GeometryType.Polygon => Primitives.surface,
                                                _ => throw new InvalidOperationException(),
                                            };
                                        }
                                    }

                                    if (aggregationTrafficSeparationScheme.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                             roleType = "association",
                                             role = "theComponent",
                                             association = new association{
                                                 S100FC_code = nameof(TrafficSeparationSchemeAggregation),
                                             },
                                             featureType = code,
                                             featureId = name,
                                             Primitive = Primitives.surface,
                                        }];
                                    }

                                    if (aidsToNavigationAssociations.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                             roleType = "association",
                                             role = "theComponent",
                                             association = new association{
                                                 S100FC_code = nameof(AidsToNavigationAssociation),
                                             },
                                             featureType = code,
                                             featureId = name,
                                             Primitive = Primitives.point,
                                        }];
                                    }

                                    return featureBindings;
                                };

                                callbackUpdate = (featureId, current, featureBindings) => {
                                    var code = Convert.ToString(current["code"]);

                                    if (aidsToNavigationAssociations.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                            roleType = "aggregation",
                                            role = "theCollection",
                                            association = new association {
                                                S100FC_code = nameof(AidsToNavigationAssociation),
                                            },
                                            featureType = nameof(TrafficSeparationScheme),
                                            featureId = featureId,
                                            Primitive = primitive,
                                        }];
                                    }
                                    else if (aggregationTrafficSeparationScheme.featureTypes.Contains(code)) {
                                        featureBindings = [.. featureBindings, new featureBinding {
                                            roleType = "aggregation",
                                            role = "theCollection",
                                            association = new association {
                                                S100FC_code = nameof(TrafficSeparationSchemeAggregation),
                                            },
                                            featureType = nameof(TrafficSeparationScheme),
                                            featureId = featureId,
                                            Primitive = primitive,
                                        }];
                                    }

                                    var _ = AttributeFlattenExtensions.UnflattenFeatureType(Convert.ToString(current["attributebindings"]), S100FC.S101.Summary.definitionReferenceFeatureTypes.Single(e => e.code.Equals(code)).type);

                                    if (_.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                        if (instance.attributeBindingsCatalogue.Any(e => nameof(scaleMinimum).Equals(e.attribute))) {
                                            _.RemoveAttribute(_.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code)));

                                            if (instance.attributeBindings.Any(e => nameof(scaleMinimum).Equals(e.S100FC_code))) {
                                                var attributeBinding = _.attributeBindings.Single(e => nameof(scaleMinimum).Equals(e.S100FC_code));
                                                _.SetAttribute(attributeBinding);
                                            }
                                            current["attributebindings"] = _.Flatten();
                                        }
                                    }

                                    return featureBindings;
                                };
                            }
                            else {
                                Logger.Current.Information($"Unknown Aggregation: {key} ({string.Join(',', aggregationCodes)})");
                                return;
                            }

                            featureBinding[] featureBindings = [];

                            var any = false;

                            Polygon? shapeSeaAreaNamedWaterArea = null;

                            Polygon[] shapeSurfaces = [];
                            Polyline[] shapeCurves = [];

                            int? compilationscale = null;

                            using (var search = surface.Search(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpper()}'"))})",
                            }, true)) {
                                while (search.MoveNext()) {
                                    any = true;
                                    var current = (Feature)search.Current;

                                    var name = current.UID();
                                    var code = Convert.ToString(current["code"]);

                                    var _compilationscale = Convert.ToInt32(current["compilationscale"]);
                                    if (compilationscale is null)
                                        compilationscale = _compilationscale;
                                    else if (compilationscale != _compilationscale)
                                        System.Diagnostics.Debugger.Break();

                                    if ("SeaAreaNamedWaterArea".Equals(code)) {
                                        //if (shapeSeaAreaNamedWaterArea is not null)
                                        //    System.Diagnostics.Debugger.Break();
                                        shapeSeaAreaNamedWaterArea = (Polygon)current.GetShape().Clone();
                                        //compilationscale = Convert.ToInt32(current["compilationscale"]);
                                    }
                                    else {
                                        shapeSurfaces = [.. shapeSurfaces, (Polygon)current.GetShape().Clone()];
                                    }

                                    featureBindings = callbackFeatureBindings(current, featureBindings);

                                }
                            }

                            using (var search = curve.Search(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpper()}'"))})",
                            }, true)) {
                                while (search.MoveNext()) {
                                    any = true;
                                    var current = (Feature)search.Current;

                                    var _compilationscale = Convert.ToInt32(current["compilationscale"]);
                                    if (compilationscale is null)
                                        compilationscale = _compilationscale;
                                    else if (compilationscale != _compilationscale)
                                        System.Diagnostics.Debugger.Break();

                                    shapeCurves = [.. shapeCurves, (Polyline)current.GetShape().Clone()];
                                    featureBindings = callbackFeatureBindings(current, featureBindings);
                                }
                            }

                            using (var search = point.Search(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', uids.Select(e => $"'{e.ToUpper()}'"))})",
                            }, true)) {
                                while (search.MoveNext()) {
                                    any = true;
                                    var current = (Feature)search.Current;

                                    var _compilationscale = Convert.ToInt32(current["compilationscale"]);
                                    if (compilationscale is null)
                                        compilationscale = _compilationscale;
                                    else if (compilationscale != _compilationscale)
                                        System.Diagnostics.Debugger.Break();

                                    featureBindings = callbackFeatureBindings(current, featureBindings);
                                }
                            }

                            if (!any) return;

                            string? featureId = null;

                            if (!compilationscale.HasValue) compilationscale = 10000000;

                            if (shapeSeaAreaNamedWaterArea is not null) {
                                using var buffer = surface.CreateRowBuffer();
                                buffer["ps"] = ps101;

                                buffer["code"] = instance.GetType().Name;
                                buffer["attributebindings"] = instance.Flatten();
                                buffer["featureBindings"] = featureBindings.Flatten();
                                buffer["informationbindings"] = "{}";
                                buffer["compilationscale"] = optimumDisplayScaleConverter(compilationscale.Value) ?? 10000000;
                                buffer["sourceIdentifier"] = instance.sourceIdentifier;
                                SetShape(buffer, shapeSeaAreaNamedWaterArea);

                                var featureN = surface.CreateRow(buffer);
                                featureId = featureN.UID();
                            }
                            else if (shapeSurfaces.Any()) {
                                var polygons = PolygonUnion.UnionConnectedPolygons(shapeSurfaces);

                                foreach (var p in polygons) {

                                    if (!instance.permittedPrimitives.Contains(Primitives.surface))
                                        System.Diagnostics.Debugger.Break();

                                    using var buffer = surface.CreateRowBuffer();
                                    buffer["ps"] = ps101;

                                    buffer["code"] = instance.GetType().Name;
                                    buffer["attributebindings"] = instance.Flatten();
                                    buffer["featureBindings"] = featureBindings.Flatten();
                                    buffer["informationbindings"] = "{}";
                                    buffer["compilationscale"] = optimumDisplayScaleConverter(compilationscale.Value) ?? 10000000;
                                    buffer["sourceIdentifier"] = instance.sourceIdentifier;
                                    SetShape(buffer, p);

                                    var featureN = surface.CreateRow(buffer);
                                    featureId = featureN.UID();
                                }
                            }
                            else if (shapeCurves.Any()) {
                                //var shape = (Polyline)GeometryEngine.Instance.Union(shapeCurves);
                                var shape = shapeCurves[0];

                                if (shapeCurves.Length > 1) {
                                    var merger = new NetTopologySuite.Operation.Linemerge.LineMerger();
                                    merger.Add(shapeCurves.Select(e => e.ToNetTopologySuite()));
                                    var linestrings = merger.GetMergedLineStrings();
                                    if (linestrings.Count() > 1)
                                        System.Diagnostics.Debugger.Break();
                                    shape = ((NetTopologySuite.Geometries.LineString)linestrings[0]).ToEsriGeometry(shape.SpatialReference);
                                }

                                if (!instance.permittedPrimitives.Contains(Primitives.curve))
                                    System.Diagnostics.Debugger.Break();

                                using var buffer = curve.CreateRowBuffer();
                                buffer["ps"] = ps101;

                                buffer["code"] = instance.GetType().Name;
                                buffer["attributebindings"] = instance.Flatten();
                                buffer["featurebindings"] = featureBindings.Flatten();
                                buffer["informationbindings"] = "{}";
                                buffer["compilationscale"] = optimumDisplayScaleConverter(compilationscale.Value) ?? 10000000;
                                buffer["sourceIdentifier"] = instance.sourceIdentifier;
                                SetShape(buffer, shape);

                                var featureN = curve.CreateRow(buffer);
                                featureId = featureN.UID();
                            }
                            else {
                                if (!instance.permittedPrimitives.Contains(Primitives.noGeometry))
                                    System.Diagnostics.Debugger.Break();

                                using var buffer = featuretype.CreateRowBuffer();
                                buffer["ps"] = ps101;

                                buffer["code"] = instance.GetType().Name;
                                buffer["attributebindings"] = instance.Flatten();
                                buffer["featureBindings"] = featureBindings.Flatten();
                                buffer["informationbindings"] = "{}";
                                buffer["sourceIdentifier"] = instance.sourceIdentifier;

                                var featureN = featuretype.CreateRow(buffer);
                                featureId = featureN.UID();
                            }
                            ;

                            //  Update featurebindings
                            using (var search = point.CreateUpdateCursor(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', featureBindings.Select(e => $"'{e.featureId}'"))})"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var code = Convert.ToString(search.Current["code"]);

                                    var json = search.Current.IsNull("featureBindings") ? "{}" : Convert.ToString(search.Current["featureBindings"])!;
                                    var _ = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                    if (_ is null)
                                        _ = [];

                                    _ = callbackUpdate(featureId, search.Current, _);

                                    search.Current["featureBindings"] = _.Flatten();
                                    search.Update(search.Current);
                                }
                            }

                            using (var search = curve.CreateUpdateCursor(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', featureBindings.Select(e => $"'{e.featureId}'"))})"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var code = Convert.ToString(search.Current["code"]);

                                    var json = search.Current.IsNull("featureBindings") ? "{}" : Convert.ToString(search.Current["featureBindings"])!;
                                    var _ = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                    if (_ is null)
                                        _ = [];

                                    _ = callbackUpdate(featureId, search.Current, _);

                                    search.Current["featureBindings"] = _.Flatten();
                                    search.Update(search.Current);
                                }
                            }

                            using (var search = surface.CreateUpdateCursor(new QueryFilter {
                                WhereClause = $"GlobalID IN ({string.Join(',', featureBindings.Select(e => $"'{e.featureId}'"))})"
                            }, true)) {
                                while (search.MoveNext()) {
                                    var code = Convert.ToString(search.Current["code"]);

                                    var json = search.Current.IsNull("featureBindings") ? "{}" : Convert.ToString(search.Current["featureBindings"])!;
                                    var _ = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                    if (_ is null)
                                        _ = [];

                                    _ = callbackUpdate(featureId, search.Current, _);

                                    search.Current["featureBindings"] = _.Flatten();
                                    search.Update(search.Current);
                                }
                            }

                        }, destination);
                    }

                    ;
                }
            }
#endif

        bridges:
            //  Bridges
            using (var destination = createTargetGeodatabase()) {
                Logger.Current.Information($"Building bridges...");

                using var surface = destination.OpenDataset<FeatureClass>(destination.GetName("surface"));

                var featuretypes = Bridge.featureBindingsDefinitions.Single(e => e.roleType.Equals("association") && e.association.Equals("BridgeAggregation")).featureTypes.Select(e => $"'{e}'");

                var whereClause = $"ps = '{ps101}' AND code IN ({string.Join(',', featuretypes)})";

                int[] compilationscales = [];
                {
                    using var cursor = surface.Search(new QueryFilter {
                        PrefixClause = "Distinct",
                        WhereClause = whereClause,
                        SubFields = "compilationscale",
                        PostfixClause = "ORDER BY compilationscale DESC",
                    }, true);

                    while (cursor.MoveNext()) {
                        var _ = Convert.ToInt32(cursor.Current["compilationscale"]);
                        compilationscales = [.. compilationscales, _];
                    }
                }

                foreach (var compilationscale in compilationscales.OrderDescending()) {
                    var hashGeometry = new Dictionary<string, Polygon>();

                    //var hashGeometryBridgesupport = new Dictionary<string, Polygon>();

                    var hashFeatureType = new Dictionary<string, S100FC.FeatureType>();

                    using var cursor = surface.Search(new QueryFilter {
                        WhereClause = whereClause + $" AND compilationscale = {compilationscale}",
                    }, true);

                    while (cursor.MoveNext()) {
                        var f = (Feature)cursor.Current;

                        S100FC.FeatureType featureType = Convert.ToString(f["code"])?.ToLowerInvariant() switch {
                            "spanfixed" => AttributeFlattenExtensions.UnflattenFeatureType<SpanFixed>(Convert.ToString(f["attributeBindings"])),
                            "spanopening" => AttributeFlattenExtensions.UnflattenFeatureType<SpanOpening>(Convert.ToString(f["attributeBindings"])),
                            "pontoon" => AttributeFlattenExtensions.UnflattenFeatureType<Pontoon>(Convert.ToString(f["attributeBindings"])),
                            "pylonbridgesupport" => AttributeFlattenExtensions.UnflattenFeatureType<PylonBridgeSupport>(Convert.ToString(f["attributeBindings"])),
                            _ => throw new NotImplementedException(),
                        };
                        hashFeatureType.Add(f.UID(), featureType);
                        hashGeometry.Add(f.UID(), (Polygon)f.GetShape().Clone());
                    }

                    var hashSetUnion = GeometryUnion.UnionConnectedPolygons([.. hashGeometry.Select(e => (e.Key, e.Value))]);

                    Store((d) => {
                        using var bufferBridge = surface.CreateRowBuffer();
                        bufferBridge["ps"] = ps101;

                        foreach (var _ in hashSetUnion) {
                            var polygon = _.Polygon;

                            var instance = new Bridge();

                            var ids = _.Keys;

                            if (hashFeatureType.Where(e => ids.Contains(e.Key)).All(e => e.Value is Pontoon)) continue;

                            var parts = ids.Where(e => BridgeParts.Instance.Parts(e) is not null).Select(e => (e, BridgeParts.Instance.Parts(e)));

                            var catbrg = parts.Where(e => !string.IsNullOrEmpty(e.Item2!.CATBRG));
                            var condtn = parts.Where(e => e.Item2!.CONDTN.HasValue);
                            var natcon = parts.Where(e => !string.IsNullOrEmpty(e.Item2!.NATCON));

                            if (hashFeatureType.Where(e => ids.Contains(e.Key)).Any(e => e.Value is SpanOpening)) {
                                instance.openingBridge = true;

                                if (catbrg.Any()) {
                                    var values = catbrg.SelectMany(e => e.Item2!.CATBRG!.Split(',', StringSplitOptions.RemoveEmptyEntries));

                                    string[] categoryOfOpeningBridge = ["3", "4", "5", "7"];
                                    if (values.Any(e => categoryOfOpeningBridge.Contains(e))) {
                                        var c = values.Where(e => categoryOfOpeningBridge.Contains(e)).Distinct();
                                        if (c.Count() != 1) {
                                            Logger.Current.Error($"Bridge having multiple categories #{c.Count()}");
                                            instance.categoryOfOpeningBridge = null;
                                        }
                                        else {
                                            instance.categoryOfOpeningBridge = c.First() switch {
                                                "3" => 3,  //  swing bridge
                                                "4" => 4,   //  lifting bridge
                                                "5" => 5,  //  bascule bridge
                                                "7" => 7,    //  drawbridge
                                                "-32767" => null,
                                                _ => throw new NotImplementedException(),
                                            };
                                        }
                                    }
                                }
                                else
                                    instance.categoryOfOpeningBridge = null;    //  UNKNOWN
                            }
                            else {
                                instance.openingBridge = false;
                            }

                            if (catbrg.Any()) {
                                var values = catbrg.SelectMany(e => e.Item2!.CATBRG!.Split(',', StringSplitOptions.RemoveEmptyEntries));

                                string[] construction = ["10", "6", "12", "8"];
                                if (values.Any(e => construction.Contains(e))) {
                                    var c = values.Where(e => construction.Contains(e)).Distinct();
                                    if (c.Count() != 1) System.Diagnostics.Debugger.Break();
                                    instance.bridgeConstruction = c.First() switch {
                                        "10" => 2,  //  viaduct
                                        "6" => 3,   //  pontoon bridge
                                        "12" => 4,  //  suspension bridge
                                        "8" => 5,   //  transporter bridge
                                        "-32767" => null,
                                        _ => throw new NotImplementedException(),
                                    };
                                }
                            }

                            if (natcon.Any()) {
                                var values = natcon.SelectMany(e => e.Item2!.NATCON!.Split(',', StringSplitOptions.RemoveEmptyEntries));

                                string[] natureOfConstruction = ["1", "2", "6", "7"];
                                if (values.Any(e => natureOfConstruction.Contains(e))) {
                                    var distinct = values.Where(e => natureOfConstruction.Contains(e)).Distinct().ToArray();
                                    if (distinct.Any()) {
                                        int?[] _natureOfConstruction = [];
                                        for (int i = 0; i < distinct.Count(); i++) {
                                            _natureOfConstruction = [.._natureOfConstruction, distinct[i] switch {
                                                "1" => 1,
                                                "2" => 2,
                                                "6" => 6,
                                                "7" => 7,
                                                "-32767" => null,
                                                _ => throw new NotImplementedException(),
                                            }];
                                        }
                                        instance.natureOfConstruction = _natureOfConstruction;
                                    }
                                }
                            }

                            if (condtn.Any()) {
                                var values = condtn.Select(e => e.Item2!.CONDTN!.Value);

                                List<int> condition = [1, 2, 5];
                                if (values.Any(e => condition.Contains(e))) {
                                    var c = values.Where(e => condition.Contains(e)).Distinct();
                                    if (c.Count() != 1) System.Diagnostics.Debugger.Break();
                                    instance.condition = c.First() switch {
                                        1 => 1, //  under construction
                                        2 => 2, //  ruined
                                        5 => 5, //  planned construction                                     
                                        -32767 => null,
                                        _ => throw new NotImplementedException(),
                                    };
                                }
                            }

                            var pylons = parts.Where(e => e.Item2!.FcSubtype == 45);
                            if (pylons.Any()) {
                                var height = pylons.Where(e => e.Item2!.HEIGHT.HasValue);
                                if (height.Any()) {
                                    var values = height.Select(e => e.Item2!.HEIGHT!.Value);

                                    instance.height = values.Max() switch {
                                        -32767 => null,
                                        _ => values.Max(),
                                    };
                                    System.Diagnostics.Debugger.Break();
                                }
                            }

                            var colour = parts.Where(e => !string.IsNullOrEmpty(e.Item2!.COLOUR));
                            if (colour.Any()) {
                                System.Diagnostics.Debugger.Break();
                            }

                            var date = parts.Where(e => !string.IsNullOrEmpty(e.Item2!.DATEND) || !string.IsNullOrEmpty(e.Item2.DATSTA));
                            if (date.Any()) {
                                var datsta = date.Where(e => !string.IsNullOrEmpty(e.Item2!.DATSTA));
                                var datend = date.Where(e => !string.IsNullOrEmpty(e.Item2!.DATEND));

                                var fixedDateRange = new fixedDateRange();
                                if (datsta.Any()) {
                                    var values = datsta.Select(e => e.Item2!.DATSTA!).Distinct();
                                    if (values.Count() > 1) System.Diagnostics.Debugger.Break();
                                    fixedDateRange.dateStart = values.First() switch {
                                        "-32767" => null,
                                        _ => values.First(),
                                    };
                                }
                                if (datend.Any()) {
                                    var values = datend.Select(e => e.Item2!.DATEND!).Distinct();
                                    if (values.Count() > 1) System.Diagnostics.Debugger.Break();
                                    fixedDateRange.dateEnd = values.First() switch {
                                        "-32767" => null,
                                        _ => values.First(),
                                    };
                                }
                                instance.fixedDateRange = fixedDateRange;
                            }

                            featureName[] featureNames = [];
                            foreach (var p in parts) {
                                var names = GetFeatureName(p.Item2!.OBJNAM, p.Item2!.NOBJNM);
                                if (names is not null) {
                                    foreach (var e in names) {
                                        if (featureNames.Any(f => f.name!.Equals(e.name, StringComparison.InvariantCultureIgnoreCase) && f.language!.Equals(e.language, StringComparison.InvariantCultureIgnoreCase)))
                                            continue;
                                        featureNames = [.. featureNames, e];
                                    }
                                }
                            }

                            if (featureNames.Any())
                                instance.featureName = featureNames;

                            var scale = parts.Select(e => e.Item2!.PLTS_COMP_SCALE!.Value).Distinct();
                            if (scale.Count() > 1) System.Diagnostics.Debugger.Break();

                            if (true == instance.openingBridge) {
                                if (!instance.attributeBindings.Any(e => e.S100FC_code.Equals("categoryOfOpeningBridge")))
                                    instance.categoryOfOpeningBridge = null;
                            }

                            bufferBridge["code"] = instance.GetType().Name;
                            bufferBridge["attributebindings"] = instance.Flatten();
                            bufferBridge["featurebindings"] = "{}";
                            bufferBridge["informationbindings"] = "{}";
                            bufferBridge["compilationscale"] = optimumDisplayScaleConverter(scale.First()) ?? 10000000;
                            bufferBridge["sourceIdentifier"] = instance.sourceIdentifier;
                            SetShape(bufferBridge, polygon);

                            var featureN = surface.CreateRow(bufferBridge);
                            var name = featureN.UID();

                            string[] aggregation = [nameof(SpanFixed), nameof(SpanOpening), nameof(Pontoon), nameof(PylonBridgeSupport)];

                            featureBinding[] bridgeFeatureBindings = [];

                            foreach (var uid in ids) {
                                var guid = Guid.Parse($"{uid.Split("::")[^1]}");
                                using var cursor = surface.CreateUpdateCursor(new QueryFilter {
                                    WhereClause = $"GlobalID = '{guid:B}'"
                                }, false);
                                cursor.MoveNext();

                                using var current = cursor.Current;

                                if (!aggregation.Contains(Convert.ToString(current["code"]))) continue;

                                var json = current.IsNull("featureBindings") ? "{}" : Convert.ToString(current["featureBindings"])!;
                                var featureBindings = AttributeFlattenExtensions.UnflattenFeatureBindings(json);
                                if (featureBindings is null)
                                    featureBindings = [];

                                featureBindings = [.. featureBindings, new featureBinding {
                                     roleType = "aggregation",
                                     role = "theCollection",
                                     association = new association{
                                         S100FC_code = nameof(BridgeAggregation),
                                     },
                                     featureType = nameof(Bridge),
                                     featureId = name,
                                     Primitive = Primitives.surface,
                                }];

                                bridgeFeatureBindings = [.. bridgeFeatureBindings, new featureBinding {
                                    roleType = "association",
                                     role = "theComponent",
                                     association = new association{
                                         S100FC_code = nameof(BridgeAggregation),
                                     },
                                     featureType = Convert.ToString(current["code"]),
                                     featureId = current.UID(),
                                     Primitive = Primitives.surface,
                                }];

                                current["featureBindings"] = featureBindings.Flatten();
                                current.Store();
                            }

                            var length = bridgeFeatureBindings.Flatten().Length;

                            featureN["featurebindings"] = bridgeFeatureBindings.Flatten();
                            featureN.Store();
                        }
                    }, destination);
                }
            }

            //  Navigational System of Marks
            using (var destination = createTargetGeodatabase()) {
                Logger.Current.Information($"Fixing Navigational System of Marks");

                Store((d) => {
                    using var surface = destination.OpenDataset<FeatureClass>(destination.GetName("surface"));

                    var whereClause = $"ps = '{ps101}' AND code IN ('NavigationalSystemOfMarks')";

                    int[] compilationscales = [];
                    {
                        using var cursor = surface.Search(new QueryFilter {
                            PrefixClause = "Distinct",
                            WhereClause = whereClause,
                            SubFields = "compilationscale",
                            PostfixClause = "ORDER BY compilationscale DESC",
                        }, true);

                        while (cursor.MoveNext()) {
                            var _ = Convert.ToInt32(cursor.Current["compilationscale"]);
                            compilationscales = [.. compilationscales, _];
                        }
                    }

                    foreach (var compilationscale in compilationscales.OrderDescending()) {
                        (string UID, int? marksNavigationalSystemOf, Polygon shape)[] navigationalSystemOfMarks = [];

                        using (var cursor = surface.Search(new QueryFilter {
                            WhereClause = whereClause + $" AND compilationscale = {compilationscale}",
                        }, true)) {
                            while (cursor.MoveNext()) {
                                var current = (Feature)cursor.Current;

                                var uid = current.UID();
                                var json = Convert.ToString(current["attributeBindings"]);
                                if (string.IsNullOrEmpty(json)) json = "{}";

                                var navigationalSystemOfMark = AttributeFlattenExtensions.UnflattenFeatureType<NavigationalSystemOfMarks>(json);

                                navigationalSystemOfMarks = [.. navigationalSystemOfMarks, (uid, navigationalSystemOfMark.marksNavigationalSystemOf, (Polygon)current.GetShape().Clone())];
                            }
                        }

                        using (var cursor = surface.CreateUpdateCursor(new QueryFilter {
                            WhereClause = $"ps = '{ps101}' AND code IN ('LocalDirectionOfBuoyage') AND compilationscale = {compilationscale}",
                        }, false)) {
                            while (cursor.MoveNext()) {
                                var current = (Feature)cursor.Current;

                                var uid = current.UID();
                                var json = Convert.ToString(current["attributeBindings"]);
                                if (string.IsNullOrEmpty(json)) json = "{}";

                                var localDirectionOfBuoyage = AttributeFlattenExtensions.UnflattenFeatureType<LocalDirectionOfBuoyage>(json);

                                foreach (var e in navigationalSystemOfMarks) {


                                    if (GeometryEngine.Instance.Disjoint(current.GetShape(), e.shape)) continue;

                                    if (GeometryEngine.Instance.Within(current.GetShape(), e.shape)) {
                                        if (e.marksNavigationalSystemOf.HasValue) {
                                            if (e.marksNavigationalSystemOf != localDirectionOfBuoyage.marksNavigationalSystemOf) {
                                                localDirectionOfBuoyage.marksNavigationalSystemOf = e.marksNavigationalSystemOf;

                                                current["attributeBindings"] = localDirectionOfBuoyage.Flatten();
                                                current.Store();
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }, destination);
            }


            using (Geodatabase source = createGeodatabase()) {
                using (var destination = createTargetGeodatabase()) {
                    Store((d) => {
                        Logger.Current.Information($"Converting Sounding Datums");
                        ImporterNIS.QueryFilter.WhereClause = $"PLTS_COMP_SCALE >= {maximumDisplayScale} AND PLTS_COMP_SCALE < {minimumDisplayScale}";
                        S101_SoundingDatum(source, destination, QueryFilter, s101ProductCoverages);
                    }, destination);
                }
            }


            //  Codes
            using (var destination = createTargetGeodatabase()) {
                var definitions = destination.GetDefinitions<TableDefinition>();

                if (definitions.Any(e => e.GetName().EndsWith("code"))) {
                    Logger.Current.Information($"Fixing codes...");

                    Func<Geodatabase, Table>[] sources = [
                            (g) => g.OpenDataset<FeatureClass>(destination.GetName("point")),
                            (g) => g.OpenDataset<FeatureClass>(destination.GetName("pointset")),
                            (g) => g.OpenDataset<FeatureClass>(destination.GetName("curve")),
                            (g) => g.OpenDataset<FeatureClass>(destination.GetName("surface")),
                            (g) => g.OpenDataset<Table>(destination.GetName("featuretype")),
                            (g) => g.OpenDataset<Table>(destination.GetName("informationtype")),
                        ];

                    Store((geodatabse) => {
                        using var code = geodatabse.OpenDataset<Table>(geodatabse.GetName("code"));
                        using var cursor = code.CreateInsertCursor();
                        using var buffer = code.CreateRowBuffer();

                        foreach (var e in sources) {
                            using var source = e(geodatabse);

                            using (var search = source.Search(new QueryFilter {
                                WhereClause = "1=1",
                                SubFields = "OBJECTID, GlobalID, code, ps",
                            }, true)) {
                                while (search.MoveNext()) {
                                    var current = search.Current;

                                    buffer["code"] = current["code"];
                                    buffer["ps"] = current["ps"];
                                    buffer["refid"] = $"{current.GetGlobalID():B}".ToUpperInvariant();
                                    cursor.Insert(buffer);
                                }
                            }
                            cursor.Flush();
                        }
                    }, destination);
                }
            }

            //  Geometry check
            Logger.Current.Information($"Checking geometry...");
            using (var destination = createTargetGeodatabase()) {
                using var surface = destination.OpenDataset<FeatureClass>(destination.GetName("surface"));
                using (var search = surface.Search(new QueryFilter {
                    WhereClause = "1=1",
                    SubFields = "OBJECTID, GlobalID, code, ps, SHAPE",
                }, true)) {
                    while (search.MoveNext()) {
                        var feature = (Feature)search.Current;

                        var polygon = (Polygon)feature.GetShape();

                        var result = polygon.ValidateWithNts(findBoundaryIntersections: true);

                        if (!result.IsValid) {
                            Logger.Current.Warning("{code}:{globalid} is not simple {ErrorType} {ErrorMessage} @{ErrorLocation}",
                                Convert.ToString(feature["code"]),
                                feature.UID(),
                                result.ErrorType,
                                result.ErrorMessage,
                                result.ErrorLocation?.ToString());
                        }

                        ////var hits = polygon.FindSelfIntersections();                        
                        ////foreach(var hit in hits) {
                        ////    Logger.Current.Debug("IntersectionHit({FirstRing}, {FirstSegment}, {SecondRing}, {SecondSegment}, {Location})",
                        ////        hit.FirstRing, hit.FirstSegment,hit.SecondRing, hit.SecondSegment, hit.Location.ToString());
                        ////}
                    }
                }
            }

            //using (Geodatabase source = createGeodatabase()) {
            //    using (var destination = createTargetGeodatabase()) {
            //        Store((d) => {
            //            ImporterNIS.QueryFilter.WhereClause = $"PLTS_COMP_SCALE >= {maximumDisplayScale} AND PLTS_COMP_SCALE < {minimumDisplayScale}";
            //            Bridges.Initialize(source, d, ImporterNIS.QueryFilter);
            //            Bridges.Instance.CreateRelations();
            //        }, destination);
            //    }
            //}

#if CREATE_SUBTYPES
            Logger.Current.Information("Creating subtypes...");
            using (var destination = createTargetGeodatabase()) {
                SchemaBuilder schemaBuilder = new SchemaBuilder(destination);

                string[] featureClasses = ["point", "pointset", "curve", "surface"];
                foreach (var featureClassName in featureClasses) {
                    var primitive = featureClassName switch {
                        "point" => S100FC.Primitives.point,
                        "pointset" => S100FC.Primitives.pointSet,
                        "curve" => S100FC.Primitives.curve,
                        "surface" => S100FC.Primitives.surface,
                        _ => throw new NotImplementedException()
                    };

                    var features = Summary.PrimitiveFeatures(primitive);

                    FeatureClassDefinition fcDefinition = destination.GetDefinition<FeatureClassDefinition>(featureClassName);

                    FeatureClassDescription fcDescription = new FeatureClassDescription(fcDefinition);

                    var definitionReferences = new Dictionary<int, string> { { 0, "UNKNOWN" } };
                    fcDescription.SubtypeFieldDescription = new SubtypeFieldDescription("sourceIdentifier", definitionReferences);
                    schemaBuilder.Modify(fcDescription);
                    schemaBuilder.Build();

                    foreach (var e in Summary.definitionReferenceFeatureTypes.Where(e => features.Contains(e.code)).OrderBy(e => e.code)) {
                        definitionReferences.Add(e.sourceIdentifier, e.code);
                    }
                    fcDescription.SubtypeFieldDescription = new SubtypeFieldDescription("sourceIdentifier", definitionReferences);
                    schemaBuilder.Modify(fcDescription);
                    schemaBuilder.Build();
                }
                {
                    var features = Summary.PrimitiveFeatures(Primitives.noGeometry);

                    var tableDefinition = destination.GetDefinition<TableDefinition>("featuretype");

                    var tableDescription = new TableDescription(tableDefinition);

                    var definitionReferences = new Dictionary<int, string> { { 0, "UNKNOWN" } };
                    tableDescription.SubtypeFieldDescription = new SubtypeFieldDescription("sourceIdentifier", definitionReferences);
                    schemaBuilder.Modify(tableDescription);
                    schemaBuilder.Build();

                    foreach (var e in Summary.definitionReferenceFeatureTypes.Where(e => features.Contains(e.code)).OrderBy(e => e.code)) {
                        definitionReferences.Add(e.sourceIdentifier, e.code);
                    }
                    tableDescription.SubtypeFieldDescription = new SubtypeFieldDescription("sourceIdentifier", definitionReferences);
                    schemaBuilder.Modify(tableDescription);
                    schemaBuilder.Build();
                }
                {
                    var tableDefinition = destination.GetDefinition<TableDefinition>("informationtype");

                    var tableDescription = new TableDescription(tableDefinition);

                    var definitionReferences = new Dictionary<int, string> { { 0, "UNKNOWN" } };
                    schemaBuilder.Modify(tableDescription);
                    schemaBuilder.Build();

                    foreach (var e in Summary.definitionReferenceInformationTypes.OrderBy(e => e.sourceIdentifier)) {
                        definitionReferences.Add(e.sourceIdentifier, e.code);
                    }
                    tableDescription.SubtypeFieldDescription = new SubtypeFieldDescription("sourceIdentifier", definitionReferences);
                    schemaBuilder.Modify(tableDescription);
                    schemaBuilder.Build();
                }
            }
#endif

            Logger.Current.Warning("Drawing-index and edition checks are not implemented; these checks have been skipped.");
            Logger.Current.Verbose("Validating...");
            using (var destination = createTargetGeodatabase()) {
                Logger.Current.Information($"Loading sanity checker");
                SanityChecker.Initialize(destination);

                Logger.Current.Information($"Validating ESRI Uknown values");
                status = SanityChecker.Instance.Check_GetEsriUnknown32767ErrorCount() == 0 ? "PASSED" : "FAILED";
                validationPassed &= status == "PASSED";
                Logger.Current.Information($"No ESRI unknown values (-32767) in S-101: {status}");

                Logger.Current.Information($"Validating default clearance");
                status = SanityChecker.Instance.Check_GetDefaultClearanceViolationCount() == 0 ? "PASSED" : "FAILED";
                validationPassed &= status == "PASSED";
                Logger.Current.Information($"No defaultClearanceViolation in S-101: {status}");

                Logger.Current.Information("Done");

                Logger.Current.Information($"!: CHECK LOGS AT: {Logger.LogDir}");
            }
            return validationPassed;
        }

    }
}
