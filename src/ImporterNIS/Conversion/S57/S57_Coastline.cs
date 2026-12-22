using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using S100FC;
using S100FC.S101.FeatureTypes;
using S100FC.S101.InformationAssociation;
using S100Framework.Applications.S57.esri;
using S100Framework.Applications.Singletons;

namespace S100Framework.Applications
{
    internal static partial class ImporterNIS
    {
        private static void S57_Coastline(string tableName, Func<string, FeatureClass> source, QueryFilter filter, Func<FeatureClass> target, Action<RowBuffer, Geometry> setShape, informationBinding<SpatialAssociation>[] spatialQuality) {
            using var dataset = source(tableName);
            Subtypes.Instance.RegisterSubtypes(dataset);

            using var featureClass = target();

            using var buffer = featureClass.CreateRowBuffer();

            using var cursor = dataset.Search(filter, true);
            int recordCount = 0;

            while (cursor.MoveNext()) {
                recordCount += 1;
                var feature = (Feature)cursor.Current;
                var current = feature;

                var objectid = current.GetObjectID();
                var globalid = current.GLOBALID();

                var longname = current.LNAM() ?? string.Empty;

                switch ($"{tableName}::{feature.FCSubtype()}".ToLowerInvariant()) {
                    case "coastlinep::1": { // SLCONS_ShorelineConstruction
                            var instance = (ShorelineConstruction)ImporterNIS.Build("SLCONS", feature);

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["attributebindings"] = instance.Flatten();

                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            SetShape(buffer, current.SHAPE());
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE()!.Value);

                            using var featureN = featureClass.CreateRow(buffer);
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, globalid, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case "coastlinel::1": { // COALNE_Coastline
                            var instance = (Coastline)ImporterNIS.Build("COALNE", feature);

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["attributebindings"] = instance.Flatten();

                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            SetShape(buffer, current.SHAPE());
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE()!.Value);

                            var informationBindings = instance.GetInformationBindings();

                            (Polyline geometry, Action<FeatureType, string>? callback)[] geometry = [((Polyline)current.SHAPE()!, default)];

                            var spatialQualityHits = SpatialAssociations.Instance.GetSpatialAttributeL(feature.GetShape());

                            if (spatialQualityHits.Any()) {
                                Geometry g = current.SHAPE()!;

                                geometry = [];

                                foreach (var p in spatialQualityHits) {
                                    //  Remove extra part if spatialQuality is longer than geometry!
                                    var difference = GeometryEngine.Instance.Difference(p, g);

                                    if (difference is Polyline polyline) {
                                        geometry = [.. geometry, ((Polyline)polyline.Clone(), (FeatureType feature, string UID) => {
                                                // Add segment-specific spatial quality without discarding the feature's existing associations.                                                
                                                feature.AddInformationBindings(UID, informationBindings?.Concat(spatialQuality).ToArray());
                                            })];
                                    }
                                    else
                                        throw new NotImplementedException();

                                    var _ = GeometryEngine.Instance.Difference(g, difference);
                                    if (_ is Polyline)
                                        g = (Polyline)_;
                                    else
                                        throw new NotImplementedException();
                                }
                                if (!g.IsEmpty) {
                                    geometry = [.. geometry, ((Polyline)g, default)];
                                }
                            }

                            foreach (var p in geometry) {
                                // Reset to the feature's bindings so a previous segment's spatial quality cannot leak into this one.
                                SetShape(buffer, p.geometry);

                                using var featureN = featureClass.CreateRow(buffer);
                                var name = featureN.UID();

                                p.callback?.Invoke(instance, name);

                                //instance.AddInformationBindings(name, instance.GetInformationBindings());

                                ConversionAnalytics.Instance.AddConverted(tableName, globalid, name);
                            }
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case "coastlinea::1": { // SLCONS_ShorelineConstruction
                            var instance = (ShorelineConstruction)ImporterNIS.Build("SLCONS", feature);

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["attributebindings"] = instance.Flatten();
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;

                            SetShape(buffer, current.SHAPE());
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE()!.Value);

                            using var featureN = featureClass.CreateRow(buffer);
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, globalid, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case "coastlinel::5": { // SLCONS_ShorelineConstruction
                            var instance = (ShorelineConstruction)ImporterNIS.Build("SLCONS", feature);

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["attributebindings"] = instance.Flatten();
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;

                            SetShape(buffer, current.SHAPE());
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE()!.Value);

                            var informationBindings = instance.GetInformationBindings();

                            (Polyline geometry, Action<FeatureType, string>? callback)[] geometry = [((Polyline)current.SHAPE()!, default)];

                            var spatialQualityHits = SpatialAssociations.Instance.GetSpatialAttributeL(feature.GetShape());

                            if (spatialQualityHits.Any()) {
                                Geometry g = current.SHAPE()!;

                                geometry = [];

                                foreach (var p in spatialQualityHits) {
                                    //  Remove extra part if spatialQuality is longer than geometry!
                                    var difference = GeometryEngine.Instance.Difference(p, g);

                                    if (difference is Polyline polyline) {
                                        geometry = [.. geometry, ((Polyline)polyline.Clone(), (FeatureType feature, string UID) => {
                                                // Add segment-specific spatial quality without discarding the feature's existing associations.                                                
                                                feature.AddInformationBindings(UID, informationBindings?.Concat(spatialQuality).ToArray());
                                            })];
                                    }
                                    else
                                        throw new NotImplementedException();

                                    var _ = GeometryEngine.Instance.Difference(g, difference);
                                    if (_ is Polyline)
                                        g = (Polyline)_;
                                    else
                                        throw new NotImplementedException();
                                }
                                if (!g.IsEmpty) {
                                    geometry = [.. geometry, ((Polyline)g, default)];
                                }
                            }

                            foreach (var p in geometry) {
                                // Reset to the feature's bindings so a previous segment's spatial quality cannot leak into this one.
                                SetShape(buffer, p.geometry);

                                using var featureN = featureClass.CreateRow(buffer);
                                var name = featureN.UID();

                                p.callback?.Invoke(instance, name);

                                //instance.AddInformationBindings(name, instance.GetInformationBindings());

                                ConversionAnalytics.Instance.AddConverted(tableName, globalid, name);
                            }
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    default:
                        // code block
                        System.Diagnostics.Debugger.Break();
                        break;
                }



            }
            Logger.Current.DataTotalCount(tableName, recordCount, ConversionAnalytics.Instance.GetConvertedCount(tableName));
        }


    }
}
