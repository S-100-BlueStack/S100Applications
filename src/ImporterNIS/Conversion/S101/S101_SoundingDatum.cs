using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using S100FC;
using S100FC.S101.FeatureTypes;
using S100Framework.Applications.S57.esri;


namespace S100Framework.Applications
{
    internal static partial class ImporterNIS
    {
        private static void S101_SoundingDatum(Geodatabase source, Geodatabase target, QueryFilter filter, S101ProductCoverage[] coverages) {
            return;
            using var metadataA = source.OpenDataset<FeatureClass>(source.GetName("MetaDataA"));

            //  M_SDAT
            using var search = metadataA.Search(new QueryFilter {
                WhereClause = $"({filter.WhereClause} AND fcsubtype = 45)",
            }, true);

            (S100FC.S101.FeatureTypes.SoundingDatum SDAT, int PLTS_COMP_SCALE, Polygon shape)[] sdat = [];

            while (search.MoveNext()) {
                var m_sdat = new MetaDataA((Feature)search.Current);

                var instance = new SoundingDatum {
                    verticalDatum = GetVerticalDatum(m_sdat.VERDAT ?? 3, ((Feature)search.Current).GetShape())!.value,
                };

                if (!string.IsNullOrEmpty(m_sdat.SORDAT)) {
                    //  TODO SORDAT ???
                }

                sdat = [.. sdat, (instance!, m_sdat.PLTS_COMP_SCALE!.Value, (Polygon)m_sdat.SHAPE!)];
            }



            if (sdat.Any()) {
                Logger.Current.Warning($"sdat.Count() = #{sdat.Count()}");
                //if (System.Diagnostics.Debugger.IsAttached) System.Diagnostics.Debugger.Break();
            }

            //  Clip DataCoverage geometries
            //var combined = PolygonBuilderEx.CreatePolygon(sdat.Select(e => e.shape));

            (SoundingDatum SoundingDatum, Polygon Coverage, int PLTS_COMP_SCALE)[] soundingDatums = sdat.Select(e => (e.SDAT, e.shape, e.PLTS_COMP_SCALE)).ToArray();

            foreach (var c in coverages) {

                var combined = PolygonBuilderEx.CreatePolygon(sdat.Where(e => e.PLTS_COMP_SCALE >= c.DataCoverage.maximumDisplayScale && e.PLTS_COMP_SCALE < c.DataCoverage.minimumDisplayScale).Select(e => e.shape));

                if (GeometryEngine.Instance.Disjoint(c.Coverage, combined)) {
                    soundingDatums = [.. soundingDatums, (new SoundingDatum {
                        verticalDatum = c.SDAT!.value,
                    }, c.Coverage, c.PLTS_COMP_SCALE)];
                    continue;
                }

                var difference = GeometryEngine.Instance.Difference(c.Coverage, combined);

                var multipart = c.Coverage;

                if (difference is Polygon polygon) {
                    if (polygon.ExteriorRingCount > 1) {
                        Polygon[] polygons = [];
                        ReadOnlySegmentCollection[] segments = [polygon.Parts[0]];
                        for (int x = 1; x < polygon.PartCount; x++) {
                            var p = PolygonBuilderEx.CreatePolygon(polygon.Parts[x]);
                            if (p.Area < 0)
                                segments = [.. segments, polygon.Parts[x]];
                            else {
                                var _ = PolygonBuilderEx.CreatePolygon(segments);
                                polygons = [.. polygons, _];
                                segments = [polygon.Parts[x]];
                            }
                        }
                        if (segments.Any()) {
                            var _ = PolygonBuilderEx.CreatePolygon(segments);
                            polygons = [.. polygons, _];
                        }

                        multipart = PolygonBuilderEx.CreatePolygon(polygons);
                    }
                    else
                        multipart = PolygonBuilderEx.CreatePolygon(polygon);
                }
                else
                    System.Diagnostics.Debugger.Break();

                if (multipart.IsEmpty) continue;

                foreach (var p in multipart.Split()) {
                    soundingDatums = [.. soundingDatums, (new SoundingDatum {
                        verticalDatum = c.SDAT!.value,
                    }, p, c.PLTS_COMP_SCALE)];
                }
            }


            //  Create SoundingDatum's
            using var featureClass = target.OpenDataset<FeatureClass>(target.GetName("surface"));

            using var buffer = featureClass.CreateRowBuffer();
            buffer["ps"] = ps101;

            foreach (var e in soundingDatums) {
                buffer["code"] = e.SoundingDatum.GetType().Name;
                buffer["attributebindings"] = e.SoundingDatum.Flatten();
                SetShape(buffer, e.Coverage);
                SetCompilationScale(buffer, e.PLTS_COMP_SCALE); buffer["sourceIdentifier"] = e.SoundingDatum.sourceIdentifier;
                using var featureN = featureClass.CreateRow(buffer); if(buffer["ps"] is null) System.Diagnostics.Debugger.Break();
                var name = featureN.UID();
            }
        }
    }
}