using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ImporterNIS.Singletons;
using S100FC;
using S100FC.S101.ComplexAttributes;
using S100FC.S101.FeatureTypes;
using S100FC.S101.SimpleAttributes;
using S100Framework.Applications.S57.esri;
using S100Framework.Applications.Singletons;

namespace S100Framework.Applications
{
    internal static partial class ImporterNIS
    {
        private static void S57_CulturalFeaturesL(Geodatabase source, Geodatabase target, QueryFilter filter) {
            var tableName = "CulturalFeaturesL";

            using var culturalFeaturesL = source.OpenDataset<FeatureClass>(source.GetName(tableName));
            Subtypes.Instance.RegisterSubtypes(culturalFeaturesL);

            Polygon[] features = [];
            using (var PortsAndServicesA = source.OpenDataset<FeatureClass>(source.GetName("PortsAndServicesA"))) {
                using (var search = PortsAndServicesA.Search(new QueryFilter {
                    WhereClause = $"({filter.WhereClause}) AND FCSubType = 80"    // PONTON_Pontoon
                }, true)) {
                    while (search.MoveNext()) {
                        var f = (Feature)search.Current;
                        var polygon = (Polygon)f.GetShape().Clone();
                        features = [.. features, polygon];
                    }
                }
            }

            Geometry? pontoons = features.Any() ? GeometryEngine.Instance.Union(features) : null;

            using var featureClass = target.OpenDataset<FeatureClass>(target.GetName("curve"));

            using var buffer = featureClass.CreateRowBuffer();

            using var cursor = culturalFeaturesL.Search(filter, true);
            int recordCount = 0;

            while (cursor.MoveNext()) {
                recordCount += 1;

                var feature = (Feature)cursor.Current;

                if (feature.GetShape() is null) continue;
                if (feature.GetShape().IsEmpty) continue;

                var current = new CulturalFeaturesL(feature);

                var objectid = current.OBJECTID ?? default;
                var globalid = current.GLOBALID;

                var fcSubtype = current.FCSUBTYPE ?? default;
                var plts_comp_scale = current.PLTS_COMP_SCALE ?? default;
                var longname = current.LNAM ?? Strings.UNKNOWN;
                var status = current.STATUS ?? default;

                switch (fcSubtype) {
                    case 1: { // BRIDGE_Bridge
                            //var instance = new Bridge();

                            var openingBridge = false;
                            List<bridgeFunction> bridgeFunctionValue = [];

                            var horclr = current.HORCLR ?? default;
                            var horacc = current.HORACC ?? default;

                            if ((current.CATBRG != default && current.CATBRG!.Contains(","))) {
                                Logger.Current.DataError(current.OBJECTID ?? -1, current.TableName, current.LNAM, "Bridge with multiple categories not supported. To be implemented.");
                                continue;
                            }

                            if (current.CATBRG != default && current.CATBRG == "1") {
                                openingBridge = false;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "2") {
                                openingBridge = true;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "3") {
                                openingBridge = true;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "4") {
                                openingBridge = true;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "5") {
                                openingBridge = true;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "6") {
                                openingBridge = false;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "7") {
                                openingBridge = true;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "8") {
                                openingBridge = false;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "9") {
                                openingBridge = false;
                                bridgeFunctionValue = [3,   /*bridgeFunction.Pedestrian*/];
                            }
                            else if (current.CATBRG != default && current.CATBRG == "10") {
                                openingBridge = false;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "11") {
                                openingBridge = false;
                                bridgeFunctionValue = [4,   /*bridgeFunction.Aqueduct*/];
                            }
                            else if (current.CATBRG != default && current.CATBRG == "12") {
                                openingBridge = false;
                            }
                            else if (current.CATBRG != default && current.CATBRG == "-32767") {
                                openingBridge = false;
                                Logger.Current.DataError(objectid, tableName, longname, $"CATBRG is unknown hence OpeningBridge unknown - OpeningBridge set to false");
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);

                            // Span
                            /*
                                For opening bridges/bridge spans the attribute VERCOP is only mandatory where there is a limited
                                vertical clearance when the bridge is open. Where VERCOP is not present for an opening
                                bridge/bridge span, the mandatory complex attribute vertical clearance open, mandatory subattribute vertical clearance unlimited will be populated as True during the automated conversion
                                process. Where VERCOP has a value or is populated with an empty (null) value, vertical clearance
                                unlimited will be populated as False.
                            */


                            verticalUncertainty verticalUncertaintyValue = null!;

                            if (openingBridge) {
                                SpanOpening instance = null!;
                                if (current.VERACC.HasValue) {
                                    verticalUncertaintyValue = new verticalUncertainty() {
                                        uncertaintyFixed = current.VERACC.Value != -32767m ? current.VERACC.Value : null,
                                    };

                                    instance = new SpanOpening() {
                                        verticalClearanceClosed = new verticalClearanceClosed() {
                                            verticalClearanceValue = current.VERCCL.HasValue && current.VERCCL.Value != -32767m ? current.VERCCL!.Value : default(decimal?),
                                            verticalUncertainty = verticalUncertaintyValue,
                                        }
                                        ,
                                        verticalClearanceOpen = new verticalClearanceOpen() {
                                            verticalClearanceValue = current.VERCOP.HasValue && current.VERCOP.Value != -32767m ? current.VERCOP!.Value : default(decimal?),
                                            //Where VERCOP has a value or is populated with an empty (null) value, vertical clearance unlimited will be populated as False.
                                            verticalClearanceUnlimited = current.VERCOP.HasValue ? !(current.VERCOP!.Value == default(decimal)) : default
                                        }
                                    };
                                }
                                else {
                                    instance = new SpanOpening() {
                                        verticalClearanceClosed = new verticalClearanceClosed() {
                                            verticalClearanceValue = current.VERCCL.HasValue && current.VERCCL.Value != -32767m ? current.VERCCL!.Value : default(decimal?),
                                        }
                                        ,
                                        verticalClearanceOpen = new verticalClearanceOpen() {
                                            verticalClearanceValue = current.VERCOP.HasValue && current.VERCOP.Value != -32767m ? current.VERCOP!.Value : default(decimal?),
                                            //Where VERCOP has a value or is populated with an empty (null) value, vertical clearance unlimited will be populated as False.
                                            verticalClearanceUnlimited = current.VERCOP.HasValue ? !(current.VERCOP!.Value == default(decimal)) : default
                                        }
                                    };

                                }
                                instance.horizontalClearanceFixed = new horizontalClearanceFixed() {
                                    horizontalClearanceValue = current.HORCLR.HasValue && current.HORCLR.Value != -32767m ? current.HORCLR!.Value : default(decimal?),
                                    horizontalDistanceUncertainty = current.HORACC.HasValue && current.HORACC.Value != -32767m ? current.HORACC!.Value : default(decimal?),
                                };

                                DateHelper.TryGetFixedDateRange(current.DATSTA, current.DATEND, out var dateRange);
                                if (dateRange != default) {
                                    instance.fixedDateRange = dateRange;
                                }

                                var verticalDatum = ImporterNIS.GetVerticalDatum(current.VERDAT, current.SHAPE!);
                                if (verticalDatum != null) {
                                    var update = true;
                                    foreach (var elm in VerticalDatums.Instance.Touch(current.SHAPE!)) {
                                        if (elm.Item2.value == verticalDatum.value) {
                                            update = false;
                                        }
                                    }
                                    if (update)
                                        instance.verticalDatum = verticalDatum.value;
                                }

                                var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                                instance.information = result.information.ToArray();
                                instance.SetInformationBindings(result.InformationBindings.ToArray());

                                buffer["ps"] = ps101;
                                buffer["code"] = instance.GetType().Name;
                                buffer["sourceIdentifier"] = instance.sourceIdentifier;
                                buffer["attributebindings"] = instance.Flatten("s101.");

                                SetShape(buffer, current.SHAPE);
                                SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                                var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                                var name = featureN.UID();

                                instance.AddInformationBindings(name, instance.GetInformationBindings());

                                BridgeParts.Instance.Add(name, current);

                                ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                                Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                            }

                            if (!openingBridge) {
                                SpanFixed instance = null!;

                                if (current.VERACC.HasValue) {
                                    verticalUncertaintyValue = new verticalUncertainty() {
                                        uncertaintyFixed = current.VERACC.Value != -32767m ? current.VERACC.Value : null,
                                    };

                                    instance = new SpanFixed() {
                                        verticalClearanceFixed = new verticalClearanceFixed() {
                                            verticalClearanceValue = current.VERCLR.HasValue && current.VERCLR.Value != -32767m ? current.VERCLR!.Value : null,
                                            verticalUncertainty = verticalUncertaintyValue
                                        }
                                    };
                                }
                                else {
                                    instance = new SpanFixed() {
                                        verticalClearanceFixed = new verticalClearanceFixed() {
                                            verticalClearanceValue = current.VERCLR.HasValue && current.VERCLR.Value != -32767m ? current.VERCLR!.Value : null,
                                        }

                                    };

                                }

                                instance.horizontalClearanceFixed = new horizontalClearanceFixed() {
                                    horizontalClearanceValue = current.HORCLR.HasValue && current.HORCLR.Value != -32767m ? current.HORCLR!.Value : default(decimal?),
                                    horizontalDistanceUncertainty = current.HORACC.HasValue && current.HORACC.Value != -32767m ? current.HORACC!.Value : default(decimal?)
                                };

                                var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                                instance.information = result.information.ToArray();
                                instance.SetInformationBindings(result.InformationBindings.ToArray());

                                if (current.PICREP != default) {
                                    instance.pictorialRepresentation = ImporterNIS.FixFilename(current.PICREP!);
                                }

                                var verticalDatum = ImporterNIS.GetVerticalDatum(current.VERDAT, current.SHAPE!);
                                if (verticalDatum != null) {
                                    var update = true;
                                    foreach (var elm in VerticalDatums.Instance.Touch(current.SHAPE!)) {
                                        if (elm.Item2.value == verticalDatum.value) {
                                            update = false;
                                        }
                                    }
                                    if (update)
                                        instance.verticalDatum = verticalDatum.value;
                                }

                                buffer["ps"] = ps101;
                                buffer["code"] = instance.GetType().Name;
                                buffer["sourceIdentifier"] = instance.sourceIdentifier;
                                buffer["attributebindings"] = instance.Flatten("s101.");

                                SetShape(buffer, current.SHAPE);
                                SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                                var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                                var name = featureN.UID();

                                instance.AddInformationBindings(name, instance.GetInformationBindings());

                                BridgeParts.Instance.Add(name, current);

                                ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                                Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));

                            }


                            ////instance.openingBridge = openingBridge;

                            ////if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                            ////    string subtype = "";

                            ////    if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                            ////        throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");

                            ////    var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                            ////    if (scamin.HasValue)
                            ////        instance.scaleMinimum = scamin.Value;
                            ////}

                            ////if (current.COLOUR != default) {
                            ////    var colour = GetColours(current.COLOUR);
                            ////    if (colour is not null && colour.Any())
                            ////        instance.colour = colour;
                            ////}

                            ////if (current.COLPAT != default) {
                            ////    if (instance.colour is not null && instance.colour.Length > 1)
                            ////        instance.colourPattern = GetColourPattern(current.COLPAT)!.value;
                            ////}

                            ////if (current.CONDTN.HasValue) {
                            ////    instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            ////}

                            ////if (current.STATUS != default) {
                            ////    instance.status = GetStatus(current.STATUS);
                            ////}

                            ////var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            ////if (featureName is not null)
                            ////    instance.featureName = featureName;

                            ////var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            ////instance.information = result.information.ToArray();
                            ////instance.SetInformationBindings(result.InformationBindings.ToArray());

                            ////buffer["ps"] = ps101;
                            ////buffer["code"] = instance.GetType().Name;
                            ////buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            ////buffer["attributebindings"] = instance.Flatten("s101.");

                            ////SetShape(buffer, current.SHAPE);
                            ////SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            ////using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                            ////var name = featureN.UID();

                            ////instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ////ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                            ////Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case 5: { // CBLOHD_CableOverhead
                            var instance = new CableOverhead();

                            if (current.CATCBL.HasValue) {

                                /*
                                        if CATCBL is 4 telephone or 5 telegraph it will convert into S-101 value 10 telecommunications cable
                                 */
                                if (current.CATCBL is 4 || current.CATCBL is 5) {
                                    instance.categoryOfCable = 10;
                                }
                                else {
                                    instance.categoryOfCable = EnumHelper.GetEnumValue(current.CATCBL.Value);
                                }
                            }

                            //TODO missing VERCCL

                            instance.verticalClearanceFixed = new() {
                                verticalUncertainty = new() {
                                    uncertaintyFixed = current.VERACC.HasValue && current.VERACC.Value != -32767m ? current.VERACC.Value : default(decimal?),
                                    uncertaintyVariableFactor = default(decimal?)
                                },
                                verticalClearanceValue = current.VERCCL.HasValue && current.VERCCL.Value != -32767m ? current.VERCCL.Value : default(decimal?),
                            };

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";

                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");

                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            var verticalDatum = ImporterNIS.GetVerticalDatum(current.VERDAT, current.SHAPE!);
                            if (verticalDatum != null) {
                                var update = true;
                                foreach (var elm in VerticalDatums.Instance.Touch(current.SHAPE!)) {
                                    if (elm.Item2.value == verticalDatum.value) {
                                        update = false;
                                    }
                                }
                                if (update)
                                    instance.verticalDatum = verticalDatum.value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetShape(buffer, current.SHAPE);
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case 10: { // CONVYR_Conveyor
                            var instance = new Conveyor();

                            if (current.CATCON.HasValue) {
                                instance.categoryOfConveyor = EnumHelper.GetEnumValue(current.CATCON.Value);
                            }
                            if (current.COLOUR != default) {
                                var colour = GetColours(current.COLOUR);
                                if (colour is not null && colour.Any())
                                    instance.colour = colour;
                            }

                            if (current.COLPAT != default) {
                                if (instance.colour is not null && instance.colour.Length > 1)
                                    instance.colourPattern = GetColourPattern(current.COLPAT)!.value;
                            }

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            DateHelper.TryGetFixedDateRange(current.DATSTA, current.DATEND, out var dateRange);
                            if (dateRange != default) {
                                instance.fixedDateRange = dateRange;
                            }

                            if (current.HEIGHT.HasValue) {
                                instance.height = current.HEIGHT.Value != -32767m ? current.HEIGHT.Value : null;
                            }
                            else {

                            }

                            // TODO: interoperabilityIdentifier

                            if (current.LIFCAP.HasValue) {
                                instance.liftingCapacity = current.LIFCAP.Value;
                            }

                            //TODO: multiplicityOfFeatures

                            if (current.PRODCT != null) {
                                var product = EnumHelper.GetEnumValues(current.PRODCT);
                                if (product is not null && product.Any())
                                    instance.product = product;
                            }

                            if (current.CONRAD.HasValue) {
                                instance.radarConspicuous = current.CONRAD.Value == 2 ? false : true;
                            }
                            if (!string.IsNullOrEmpty(current.SORDAT)) {
                                if (DateHelper.TryConvertSordat(current.SORDAT, out var reportedDate)) {
                                    instance.reportedDate = reportedDate;
                                }
                                else {
                                    Logger.Current.DataError(current.OBJECTID ?? -1, current.GetType().Name, current.LNAM ?? "Unknown LNAM", $"Cannot convert date {current.SORDAT}");
                                }
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            instance.verticalClearanceFixed = new() {
                                verticalUncertainty = new() {
                                    uncertaintyFixed = current.VERACC.HasValue && current.VERACC.Value != -32767m ? current.VERACC.Value : default(decimal?),
                                    uncertaintyVariableFactor = default(decimal?)
                                },
                                //verticalClearanceValue = current.VERCOP.HasValue && current.VERCOP.Value != -32767m ? current.VERCOP.Value : default(decimal?),
                                verticalClearanceValue = current.VERCLR.HasValue && current.VERCLR.Value != -32767m ? current.VERCLR.Value : default(decimal?),
                            };

                            var verticalDatum = ImporterNIS.GetVerticalDatum(current.VERDAT, current.SHAPE!);
                            if (verticalDatum != null) {
                                var update = true;
                                foreach (var elm in VerticalDatums.Instance.Touch(current.SHAPE!)) {
                                    if (elm.Item2.value == verticalDatum.value) {
                                        update = false;
                                    }
                                }
                                if (update)
                                    instance.verticalDatum = verticalDatum.value;
                            }

                            if (current.VERLEN.HasValue) {
                                instance.verticalLength = current.VERLEN.Value != -32767m ? current.VERLEN.Value : null;
                            }

                            if (current.CONVIS.HasValue /*&& current.CONVIS.Value != -32767*/) {
                                instance.visualProminence = EnumHelper.GetEnumValue(current.CONVIS.Value);
                            }

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";

                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");

                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            if (current.PICREP != default) {
                                instance.pictorialRepresentation = ImporterNIS.FixFilename(current.PICREP!);
                            }

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetShape(buffer, current.SHAPE);
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case 15: { // DAMCON_Dam
                            var instance = new Dam();

                            if (current.CATDAM.HasValue) {
                                instance.categoryOfDam = EnumHelper.GetEnumValue(current.CATDAM.Value);
                            }

                            if (current.COLOUR != default) {
                                var colour = GetColours(current.COLOUR);
                                if (colour is not null && colour.Any())
                                    instance.colour = colour;
                            }

                            if (current.COLPAT != default) {
                                if (instance.colour is not null && instance.colour.Length > 1)
                                    instance.colourPattern = GetColourPattern(current.COLPAT)!.value;
                            }

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            DateHelper.TryGetFixedDateRange(current.DATSTA, current.DATEND, out var dateRange);
                            if (dateRange != default) {
                                instance.fixedDateRange = dateRange;
                            }
                            if (current.HEIGHT.HasValue) {
                                instance.height = current.HEIGHT.Value != -32767m ? current.HEIGHT.Value : null;
                            }
                            else {

                            }

                            // TODO: interoperabilityIdentifier

                            if (current.NATCON != default) {
                                var natureOfConstruction = EnumHelper.GetEnumValues(current.NATCON);
                                if (natureOfConstruction is not null && natureOfConstruction.Any())
                                    instance.natureOfConstruction = natureOfConstruction;
                            }

                            if (current.CONRAD.HasValue) {
                                instance.radarConspicuous = current.CONRAD.Value == 2 ? false : true;
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            if (current.VERLEN.HasValue) {
                                instance.verticalLength = current.VERLEN.Value != -32767m ? current.VERLEN.Value : null;
                            }
                            else {
                                //instance.verticalLength = default(decimal?);
                            }

                            if (current.CONVIS.HasValue /*&& current.CONVIS.Value != -32767*/) {
                                instance.visualProminence = EnumHelper.GetEnumValue(current.CONVIS.Value);
                            }

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";

                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");

                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetShape(buffer, current.SHAPE);
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case 20: { // FNCLNE_FenceWall
                            var instance = new FenceWall();

                            if (current.CATFNC.HasValue) {
                                instance.categoryOfFence = EnumHelper.GetEnumValue(current.CATFNC.Value);
                            }

                            if (current.COLOUR != default) {
                                var colour = ImporterNIS.GetColours(current.COLOUR);
                                if (colour is not null && colour.Any())
                                    instance.colour = colour;
                            }
                            if (current.COLPAT != default) {
                                if (instance.colour is not null && instance.colour.Length > 1)
                                    instance.colourPattern = GetColourPattern(current.COLPAT)!.value;
                            }

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            if (current.ELEVAT.HasValue) {
                                instance.elevation = current.ELEVAT.Value == -32767m ? null : current.ELEVAT.Value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            if (current.HEIGHT.HasValue) {
                                instance.height = current.HEIGHT.Value != -32767m ? current.HEIGHT.Value : null;
                            }
                            else {

                            }

                            // TODO: interoperabilityIdentifier

                            if (current.NATCON != default) {
                                var natureOfConstruction = EnumHelper.GetEnumValues(current.NATCON);
                                if (natureOfConstruction is not null && natureOfConstruction.Any())
                                    instance.natureOfConstruction = natureOfConstruction;
                            }

                            if (current.CONRAD.HasValue) {
                                instance.radarConspicuous = current.CONRAD.Value == 0 ? true : false;
                            }

                            if (!string.IsNullOrEmpty(current.SORDAT)) {
                                if (DateHelper.TryConvertSordat(current.SORDAT, out var reportedDate)) {
                                    instance.reportedDate = reportedDate;
                                }
                                else {
                                    Logger.Current.DataError(current.OBJECTID ?? -1, current.GetType().Name, current.LNAM ?? "Unknown LNAM", $"Cannot convert date {current.SORDAT}");
                                }
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            if (current.VERLEN.HasValue) {
                                instance.verticalLength = current.VERLEN.Value != -32767m ? current.VERLEN.Value : null;
                            }

                            if (current.CONVIS.HasValue /*&& current.CONVIS.Value != -32767*/) {
                                instance.visualProminence = EnumHelper.GetEnumValue(current.CONVIS.Value);
                            }

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";

                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");

                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetShape(buffer, current.SHAPE);
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;
                    case 25: { // FORSTC_FortifiedStructure
                            var instance = new FortifiedStructure();

                            if (current.CATFOR.HasValue) {
                                instance.categoryOfFortifiedStructure = EnumHelper.GetEnumValue(current.CATFOR.Value);
                            }

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            if (current.HEIGHT.HasValue) {
                                instance.height = current.HEIGHT.Value != -32767m ? current.HEIGHT.Value : null;
                            }
                            else {

                            }

                            // TODO: interoperabilityIdentifier

                            if (current.NATCON != default) {
                                var natureOfConstruction = EnumHelper.GetEnumValues(current.NATCON);
                                if (natureOfConstruction is not null && natureOfConstruction.Any())
                                    instance.natureOfConstruction = natureOfConstruction;
                            }

                            if (current.CONRAD.HasValue) {
                                instance.radarConspicuous = current.CONRAD.Value == 0 ? true : false;
                            }

                            if (!string.IsNullOrEmpty(current.SORDAT)) {
                                if (DateHelper.TryConvertSordat(current.SORDAT, out var reportedDate)) {
                                    instance.reportedDate = reportedDate;
                                }
                                else {
                                    Logger.Current.DataError(current.OBJECTID ?? -1, current.GetType().Name, current.LNAM ?? "Unknown LNAM", $"Cannot convert date {current.SORDAT}");
                                }
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            if (current.VERLEN.HasValue) {
                                instance.verticalLength = current.VERLEN.Value != -32767m ? current.VERLEN.Value : null;
                            }

                            if (current.CONVIS.HasValue /*&& current.CONVIS.Value != -32767*/) {
                                instance.visualProminence = EnumHelper.GetEnumValue(current.CONVIS.Value);
                            }

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";

                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");

                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            if (current.PICREP != default) {
                                instance.pictorialRepresentation = ImporterNIS.FixFilename(current.PICREP!);
                            }

                            instance.inTheWater = pontoons is not null ? GeometryEngine.Instance.Within(current!.SHAPE!, pontoons) : false;
                            //instance.inTheWater = !LandAreas.Instance.Touch(current!.SHAPE!).Any();

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetShape(buffer, current.SHAPE);
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case 30: { // LNDMRK_Landmark
                            throw new NotImplementedException($"No LNDMRK_Landmark in DK | GL. {tableName}");
                        }

                    case 35: { // PIPOHD_PipelineOverhead
                            var instance = new PipelineOverhead();

                            if (current.CATPIP != default) {
                                instance.categoryOfPipelinePipe = EnumHelper.GetEnumValue(current.CATPIP);
                            }

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            DateHelper.TryGetFixedDateRange(current.DATSTA, current.DATEND, out var dateRange);
                            if (dateRange != default) {
                                instance.fixedDateRange = dateRange;
                            }

                            // TODO: interoperabilityIdentifier

                            // TODO: multiplicityOfFeatures

                            if (current.PRODCT != null) {
                                var product = EnumHelper.GetEnumValues(current.PRODCT);
                                if (product is not null && product.Any())
                                    instance.product = product;
                            }

                            if (current.CONRAD.HasValue) {
                                instance.radarConspicuous = current.CONRAD.Value == 2 ? false : true;
                            }

                            if (!string.IsNullOrEmpty(current.SORDAT)) {
                                if (DateHelper.TryConvertSordat(current.SORDAT, out var reportedDate)) {
                                    instance.reportedDate = reportedDate;
                                }
                                else {
                                    Logger.Current.DataError(current.OBJECTID ?? -1, current.GetType().Name, current.LNAM ?? "Unknown LNAM", $"Cannot convert date {current.SORDAT}");
                                }
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            instance.verticalClearanceFixed = new() {
                                verticalUncertainty = new() {
                                    uncertaintyFixed = current.VERACC.HasValue && current.VERACC.Value != -32767m ? current.VERACC.Value : default(decimal?),
                                    uncertaintyVariableFactor = default(decimal?)
                                },
                                //verticalClearanceValue = default(decimal?)
                                //verticalClearanceValue = current.VERCOP.HasValue && current.VERCOP.Value != -32767m ? current.VERCOP.Value : default(decimal?),
                                //verticalClearanceValue = current.VERCLR.HasValue && current.VERCLR.Value != -32767m ? current.VERCLR.Value : default(decimal?),
                                verticalClearanceValue = current.VERCCL.HasValue && current.VERCCL.Value != -32767m ? current.VERCCL.Value : default(decimal?),
                            };

                            if (current.CONVIS.HasValue) {
                                instance.visualProminence = EnumHelper.GetEnumValue(current.CONVIS.Value);
                            }

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";
                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");
                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetShape(buffer, current.SHAPE);
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case 40: { // RAILWY_Railway
                            var instance = new Railway();

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            if (current.HEIGHT.HasValue) {
                                instance.height = current.HEIGHT.Value != -32767m ? current.HEIGHT.Value : null;
                            }
                            else {

                            }

                            // TODO: interoperabilityIdentifier
                            if (!string.IsNullOrEmpty(current.SORDAT)) {
                                if (DateHelper.TryConvertSordat(current.SORDAT, out var reportedDate)) {
                                    instance.reportedDate = reportedDate;
                                }
                                else {
                                    Logger.Current.DataError(current.OBJECTID ?? -1, current.GetType().Name, current.LNAM ?? "Unknown LNAM", $"Cannot convert date {current.SORDAT}");
                                }
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";
                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");
                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            Geometry[] geometries = [];

                            if (current.SHAPE is Polyline polyline) {
                                var linestrings = polyline.ToNetTopologySuite().SplitAtSelfIntersections();
                                if (linestrings.Count > 1) {
                                    geometries = [.. linestrings.Select(e => e.ToEsriGeometry(polyline.SpatialReference))];
                                }
                                else
                                    geometries = [polyline];

                                //var points = polyline.Points.Select(e => $"{e.X}, {e.Y}").ToArray();

                                //MapPoint[] parts = [polyline.Points[0]];
                                //int i = 1;
                                //for (; i < points.Length; i++) {
                                //    parts = [.. parts, polyline.Points[i]];

                                //    var p = $"{polyline.Points[i].X}, {polyline.Points[i].Y}";
                                //    if (i != Array.LastIndexOf(points, p)) {
                                //        geometries = [.. geometries, PolylineBuilderEx.CreatePolyline(parts)];
                                //        parts = [polyline.Points[i]];
                                //    }
                                //}
                                //if (parts.Any())
                                //    geometries = [.. geometries, PolylineBuilderEx.CreatePolyline(parts)];
                            }
                            else
                                geometries = [current.SHAPE!];

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            var name = "";
                            foreach (var shape in geometries) {
                                SetShape(buffer, shape);

                                using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                                var n = featureN.UID();

                                instance.AddInformationBindings(n, instance.GetInformationBindings());

                                name += $"{n},";

                            }
                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case 45: { // ROADWY_Road
                            var instance = new Road();

                            if (current.CATROD.HasValue) {
                                instance.categoryOfRoad = EnumHelper.GetEnumValue(current.CATROD.Value);
                            }

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            // TODO: interoperabilityIdentifier

                            if (current.NATCON != default) {
                                var natureOfConstruction = EnumHelper.GetEnumValues(current.NATCON);
                                if (natureOfConstruction is not null && natureOfConstruction.Any())
                                    instance.natureOfConstruction = natureOfConstruction;
                            }

                            if (!string.IsNullOrEmpty(current.SORDAT)) {
                                if (DateHelper.TryConvertSordat(current.SORDAT, out var reportedDate)) {
                                    instance.reportedDate = reportedDate;
                                }
                                else {
                                    Logger.Current.DataError(current.OBJECTID ?? -1, current.GetType().Name, current.LNAM ?? "Unknown LNAM", $"Cannot convert date {current.SORDAT}");
                                }
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";
                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");
                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            Geometry[] geometries = [];

                            if (current.SHAPE is Polyline polyline) {
                                var linestrings = polyline.ToNetTopologySuite().SplitAtSelfIntersections();
                                if (linestrings.Count > 1) {
                                    geometries = [.. linestrings.Select(e => e.ToEsriGeometry(polyline.SpatialReference))];
                                }
                                else
                                    geometries = [polyline];

                                //var points = polyline.Points.Select(e => $"{e.X}, {e.Y}").ToArray();

                                //MapPoint[] parts = [polyline.Points[0]];
                                //int i = 1;
                                //for (; i < points.Length; i++) {
                                //    parts = [.. parts, polyline.Points[i]];

                                //    var p = $"{polyline.Points[i].X}, {polyline.Points[i].Y}";
                                //    if (i != Array.LastIndexOf(points, p)) {
                                //        geometries = [.. geometries, PolylineBuilderEx.CreatePolyline(parts)];
                                //        parts = [polyline.Points[i]];
                                //    }
                                //}
                                //if (parts.Any())
                                //    geometries = [.. geometries, PolylineBuilderEx.CreatePolyline(parts)];

                                //if (geometries.Length > 1) {
                                //    var linestring = polyline.ToNetTopologySuite();
                                //}

                            }
                            else
                                geometries = [current.SHAPE!];

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            var name = "";
                            foreach (var shape in geometries) {
                                SetShape(buffer, shape);

                                using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                                var n = featureN.UID();

                                instance.AddInformationBindings(n, instance.GetInformationBindings());

                                name += $"{n},";
                            }
                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name.TrimEnd(','));
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;

                    case 50: { // RUNWAY_Runway
                            var instance = new Runway();

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            // TODO: interoperabilityIdentifier

                            if (current.NATCON != default) {
                                var natureOfConstruction = EnumHelper.GetEnumValues(current.NATCON);
                                if (natureOfConstruction is not null && natureOfConstruction.Any())
                                    instance.natureOfConstruction = natureOfConstruction;
                            }

                            DateHelper.TryGetPeriodicDateRange(current.PERSTA, current.PEREND, out var periodicDateRange);
                            if (periodicDateRange != default) {
                                instance.periodicDateRange = periodicDateRange;
                            }
                            if (!string.IsNullOrEmpty(current.SORDAT)) {
                                if (DateHelper.TryConvertSordat(current.SORDAT, out var reportedDate)) {
                                    instance.reportedDate = reportedDate;
                                }
                                else {
                                    Logger.Current.DataError(current.OBJECTID ?? -1, current.GetType().Name, current.LNAM ?? "Unknown LNAM", $"Cannot convert date {current.SORDAT}");
                                }
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";
                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");
                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetShape(buffer, current.SHAPE);
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
                            Logger.Current.DataObject(objectid, tableName, longname, System.Text.Json.JsonSerializer.Serialize(instance, ImporterNIS.jsonSerializerOptions));
                        }
                        break;
                    case 55: { // TUNNEL_Tunnel
                            var instance = new Tunnel();

                            if (current.CONDTN.HasValue) {
                                instance.condition = GetCondition(current.CONDTN.Value)?.value;
                            }

                            var featureName = GetFeatureName(current.OBJNAM, current.NOBJNM);
                            if (featureName is not null)
                                instance.featureName = featureName;

                            instance.horizontalClearanceFixed = new horizontalClearanceFixed() {
                                horizontalClearanceValue = current.HORCLR.HasValue && current.HORCLR.Value != -32767m ? current.HORCLR!.Value : default(decimal?),
                                horizontalDistanceUncertainty = current.HORACC.HasValue && current.HORACC.Value != -32767m ? current.HORACC!.Value : default(decimal?),
                            };

                            // TODO: interoperabilityIdentifier

                            if (!string.IsNullOrEmpty(current.SORDAT)) {
                                if (DateHelper.TryConvertSordat(current.SORDAT, out var reportedDate)) {
                                    instance.reportedDate = reportedDate;
                                }
                                else {
                                    Logger.Current.DataError(current.OBJECTID ?? -1, current.GetType().Name, current.LNAM ?? "Unknown LNAM", $"Cannot convert date {current.SORDAT}");
                                }
                            }

                            if (current.STATUS != default) {
                                instance.status = GetStatus(current.STATUS);
                            }

                            instance.verticalClearanceFixed = new() {
                                verticalUncertainty = new() {
                                    uncertaintyFixed = current.VERACC.HasValue && current.VERACC.Value != -32767m ? current.VERACC.Value : default(decimal?),
                                    uncertaintyVariableFactor = default(decimal?)
                                },
                                //verticalClearanceValue = default(decimal?)
                                //verticalClearanceValue = current.VERCOP.HasValue && current.VERCOP.Value != -32767m ? current.VERCOP.Value : default(decimal?),
                                //verticalClearanceValue = current.VERCLR.HasValue && current.VERCLR.Value != -32767m ? current.VERCLR.Value : default(decimal?),
                                verticalClearanceValue = current.VERCCL.HasValue && current.VERCCL.Value != -32767m ? current.VERCCL.Value : default(decimal?),
                            };

                            var verticalDatum = ImporterNIS.GetVerticalDatum(current.VERDAT, current.SHAPE!);
                            if (verticalDatum != null) {
                                var update = true;
                                foreach (var elm in VerticalDatums.Instance.Touch(current.SHAPE!)) {
                                    if (elm.Item2.value == verticalDatum.value) {
                                        update = false;
                                    }
                                }
                                if (update)
                                    instance.verticalDatum = verticalDatum.value;
                            }

                            if (current.PLTS_COMP_SCALE.HasValue && current.SHAPE != null) {
                                string subtype = "";
                                if (current.TableName != default && current.FCSUBTYPE.HasValue && !Subtypes.Instance.TryGetSubtype(current.TableName, current.FCSUBTYPE.Value, out subtype))
                                    throw new NotSupportedException($"Unknown subtype for {current.TableName}, {current.FCSUBTYPE.Value}");
                                var scamin = Scamin.Instance.GetMinimumScale(current, subtype, current.PLTS_COMP_SCALE!.Value, isRelatedToStructure: false);
                                if (scamin.HasValue)
                                    instance.scaleMinimum = scamin.Value;
                            }

                            var result = ImporterNIS.AddInformation(current.OBJECTID!.Value, current.TableName!, current.NTXTDS, current.TXTDSC, current.INFORM, current.NINFOM);
                            instance.information = result.information.ToArray();
                            instance.SetInformationBindings(result.InformationBindings.ToArray());

                            if (current.PICREP != default) {
                                instance.pictorialRepresentation = ImporterNIS.FixFilename(current.PICREP!);
                            }

                            buffer["ps"] = ps101;
                            buffer["code"] = instance.GetType().Name;
                            buffer["sourceIdentifier"] = instance.sourceIdentifier;
                            buffer["attributebindings"] = instance.Flatten("s101.");

                            SetShape(buffer, current.SHAPE);
                            SetCompilationScale(buffer, current.PLTS_COMP_SCALE!.Value);

                            using var featureN = featureClass.CreateRow(buffer); if (buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                            var name = featureN.UID();

                            instance.AddInformationBindings(name, instance.GetInformationBindings());

                            ConversionAnalytics.Instance.AddConverted(tableName, current.GLOBALID, name);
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