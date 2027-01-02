using ArcGIS.Core.Data;
using ArcGIS.Core.Events;
using ArcGIS.Desktop.Editing.Events;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Framework.Utilities;
using ArcGIS.Desktop.Mapping;
using ArcGIS.Desktop.Mapping.Events;

//using S100FC.Catalogues;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml.Linq;
using IO = System.IO;

namespace NuvionPro
{
    internal class Module : ArcGIS.Desktop.Framework.Contracts.Module
    {
        private static Module _this = null;

        private List<string> RegisteredFeatureLayers = [];

        private List<SubscriptionToken> _createdEventTokens = [];
        private List<SubscriptionToken> _changedEventTokens = [];

        /// <summary>
        /// Retrieve the singleton instance to this module here
        /// </summary>
        public static Module Current => _this ??= (Module)FrameworkApplication.FindModule("NuvionPro_Module");

        private SubscriptionToken _tokenActiveMapViewChangedEvent;
        private SubscriptionToken _tokenLayersAddedEvent;
        private SubscriptionToken _tokenStandaloneTablesAddedEvent;

        public record FeatureCatalogue(string Name, string FullPath)
        {
            public string ID => $"S-{this.Name.Substring(0, 3)}";

            public XElement[] Constraints { get; set; } = [];
        }

        private ImmutableArray<FeatureCatalogue> _featureCatalogues = ImmutableArray<FeatureCatalogue>.Empty;

        public FeatureCatalogue[] GetFeatureCatalogues() => this._featureCatalogues.ToArray();

        public string[] GetFeatureCatalogueNames() => this._featureCatalogues.Select(e => e.Name).ToArray();

        public FeatureCatalogue GetFeatureCatalogue(string name) => this._featureCatalogues.Single(e => e.ID.Equals(name));

        //public XElement[] Rules { get; set; } = [];

        /// <summary>
        /// A new MapView is incoming
        /// </summary>
        /// <param name="args"></param>
        private async void OnActiveMapViewChanged(ActiveMapViewChangedEventArgs args) {
            Logger.Current.Trace(nameof(OnActiveMapViewChanged));

            EventLog.Write(EventLog.EventType.Debug, "NuvionPro::OnActiveMapViewChanged()");

            foreach (var e in this._changedEventTokens) {
                RowChangedEvent.Unsubscribe(e);
            }
            foreach (var e in this._createdEventTokens) {
                RowCreatedEvent.Unsubscribe(e);
            }
            this._createdEventTokens = [];

            Map incomingMap = args?.IncomingView?.Map;
            if (incomingMap == null)
                return;

            EventLog.Write(EventLog.EventType.Debug, $"NuvionPro::OnActiveMapViewChanged(layers:{incomingMap.Layers.Count()})");
            foreach (var table in incomingMap.GetStandaloneTablesAsFlattenedList()) {
                if (table.Name.Equals("attributebinding", StringComparison.OrdinalIgnoreCase))
                    continue;
                await RegisterStandaloneTableGuidAsync(table);
            }

            // process each layer to see if the layer needs the custom attribute tab
            foreach (var featLayer in incomingMap.GetLayersAsFlattenedList().OfType<FeatureLayer>()) {
                await RegisterFeatureClassGuidAsync(featLayer);
            }
        }

        private async void OnLayersAdded(LayerEventsArgs args) {
            Logger.Current.Trace(nameof(OnLayersAdded));

            EventLog.Write(EventLog.EventType.Debug, $"NuvionPro::OnLayersAdded(layers:{args.Layers.Count()})");

            foreach (var featLayer in GetLayersAsFlattenedList(args.Layers)) {
                await RegisterFeatureClassGuidAsync(featLayer);
            }
        }

        private async void OnStandaloneTablesAdded(StandaloneTableEventArgs args) {
            Logger.Current.Trace(nameof(OnStandaloneTablesAdded));

            EventLog.Write(EventLog.EventType.Debug, $"NuvionPro::OnStandaloneTablesAdded(layers:{args.Tables.Count()})");

            foreach (var table in args.Tables) {
                await RegisterStandaloneTableGuidAsync(table);
            }
        }

        private static IEnumerable<FeatureLayer> GetLayersAsFlattenedList(ICollection<Layer> layer) {
            foreach (var l1 in layer) {
                if (l1 is FeatureLayer featureLayer)
                    yield return featureLayer;
                if (l1 is GroupLayer groupLayer) {
                    foreach (var l2 in GetLayersAsFlattenedList(groupLayer.Layers))
                        yield return l2;
                }
            }
            yield break;
        }

        #region Overrides

        private Dictionary<string, string> _constraints = new Dictionary<string, string>();

        protected override bool Initialize() {
            Logger.Current.Info("--- Welcome -------------------------------------");

            AppDomain.CurrentDomain.UnhandledException += (sender, e) => {
                if (System.Diagnostics.Debugger.IsAttached)
                    System.Diagnostics.Debugger.Break();

                EventLog.Write(EventLog.EventType.Error, "NuvionPro::Caught unhandled exception!" + Environment.NewLine + e.ExceptionObject);
                Logger.Current.Fatal((Exception)e.ExceptionObject, "Caught unhandled exception!");
            };
            EventLog.Write(EventLog.EventType.Information, "NuvionPro::Initialize()");

            this._tokenActiveMapViewChangedEvent = ActiveMapViewChangedEvent.Subscribe(OnActiveMapViewChanged);

            this._tokenLayersAddedEvent = LayersAddedEvent.Subscribe(OnLayersAdded);
            this._tokenStandaloneTablesAddedEvent = StandaloneTablesAddedEvent.Subscribe(OnStandaloneTablesAdded);

            //this._featureCatalogues = FeatureCatalogue.Catalogues;

            string path = System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            foreach (var catalogue in System.IO.Directory.GetFiles(System.IO.Path.Combine(path, "GeospatialInformationRegistry"), "*FC*.xml")) {
                var featureCatalogue = new FeatureCatalogue(System.IO.Path.GetFileNameWithoutExtension(catalogue), System.IO.Path.GetFullPath(catalogue));

                var constraints = IO.Path.Combine(IO.Path.GetDirectoryName(catalogue), $"{IO.Path.GetFileNameWithoutExtension(catalogue)}.constraints.xml");
                if (IO.File.Exists(constraints)) {
                    featureCatalogue.Constraints = [.. XDocument.Load(constraints).Descendants("Rule")];
                }
                this._featureCatalogues = [.. this._featureCatalogues, featureCatalogue];
            }

            //var rules = XDocument.Load(System.IO.Path.Combine(path, "GeospatialInformationRegistry", "constraints.xml"));
            //this.Rules = [.. rules.Descendants("Rule")];

            return base.Initialize();
        }

        protected override void Uninitialize() {
            StandaloneTablesAddedEvent.Unsubscribe(this._tokenStandaloneTablesAddedEvent);
            LayersAddedEvent.Unsubscribe(this._tokenLayersAddedEvent);
            ActiveMapViewChangedEvent.Unsubscribe(this._tokenActiveMapViewChangedEvent);

            foreach(var e in this._changedEventTokens) {
                RowChangedEvent.Unsubscribe(e);
            }
            foreach (var e in this._createdEventTokens) {
                RowCreatedEvent.Unsubscribe(e);
            }

            base.Uninitialize();
        }

        /// <summary>
        /// Called by Framework when ArcGIS Pro is closing
        /// </summary>
        /// <returns>False to prevent Pro from closing, otherwise True</returns>
        protected override bool CanUnload() {
            //TODO - add your business logic
            //return false to ~cancel~ Application close
            return true;
        }

        #endregion Overrides

        #region Register Guid with Feature Class to add Custom Tab to Edit Attributes Dockpane

        /// <summary>
        /// Register Feature Class with GUID defined in config.daml categories
        /// </summary>
        /// <param name="layer"></param>
        internal Task RegisterFeatureClassGuidAsync(FeatureLayer layer) {
            //Logger.Current.Debug("{method}({name})", nameof(RegisterFeatureClassGuidAsync), layer.Name);

            return QueuedTask.Run(() => {
                //note: These methods must be called on the Main CIM Thread. Use QueuedTask.Run.
                var fc = layer.GetFeatureClass();
                if (fc is null)
                    return;

                var metadata = layer.GetMetadata();
                if (!metadata.Contains("<keyword>nuvionpro</keyword>") && !fc.GetName().EndsWith("pointset"))
                    return;

                var fcName = fc.GetName();
                //if (!fcName.Equals(Module1.TaxParcelPolygonLayerName)) 
                //    return;

                var table = layer.GetTable();

                var join = table.IsJoinedTable() ? table.GetJoin() : default;


                // This Guid defines the "Custom Tab" in the config.daml                
                Guid extension = new("{981f7707-9c4e-4b1c-9ecd-9d63946e943d}");

                if (!fc.GetHasActivationExtension(extension)) {
                    CoreDataExtensions.AddActivationExtension(fc, extension);
                }

                // remember the registration
                if (!RegisteredFeatureLayers.Contains(fcName)) {
                    RegisteredFeatureLayers.Add(fcName);
                    EventLog.IncrementCounter("NuvionPro::FeatureLayer");
                }
            });
        }

        /// <summary>
        /// Register Standalone Table with GUID defined in config.daml categories
        /// </summary>
        /// <param name="featureLayer"></param>
        internal Task RegisterStandaloneTableGuidAsync(StandaloneTable layer) {
            Logger.Current.Debug("{method}({name})", nameof(RegisterFeatureClassGuidAsync), layer.Name);

            return QueuedTask.Run(() => {
                var table = layer.GetTable();
                if (table is null)
                    return;

                var metadata = layer.GetMetadata();
                if (!metadata.Contains("<keyword>nuvionpro</keyword>"))
                    return;

                var fcName = table.GetName();

                var join = table.IsJoinedTable() ? table.GetJoin() : default;

                // This Guid defines the "Custom Tab" in the config.daml                
                Guid extension = new("{981f7707-9c4e-4b1c-9ecd-9d63946e943d}");

                if (!table.GetHasActivationExtension(extension)) {
                    CoreDataExtensions.AddActivationExtension(table, extension);
                }
                
                // remember the registration
                if (!RegisteredFeatureLayers.Contains(fcName)) {
                    RegisteredFeatureLayers.Add(fcName);


                    var name = fcName.Split('.')[^1].ToLowerInvariant();

                    Action subscripe = name switch {
                        "point" or "pointset" or "curve" or "surface" or "featuretype" or "informationtype" => () => {
                            var rowChangedToken = RowChangedEvent.Subscribe(OnRowChanged, table);
                            _changedEventTokens.Add(rowChangedToken);
                        },
                        "code" => () => { },
                        "featurebinding" or "informationbinding" => () => { },
                        _ => () => { },
                    };

                    subscripe();

                    //{
                    //    var rowCreatedToken = RowCreatedEvent.Subscribe(OnRowChanged, table);
                    //    _createdEventTokens.Add(rowCreatedToken);

                    //    var rowChangedToken = RowChangedEvent.Subscribe(OnRowChanged, table);
                    //    _changedEventTokens.Add(rowChangedToken);
                    //}

                    EventLog.IncrementCounter("NuvionPro::StandaloneTable");
                }
            });
        }

        private static void OnRowChanged(RowChangedEventArgs args) {
            if (args.Row.HasValueChanged(args.Row.FindField("ps"))) {
                args.Operation.Modify(
                    args.Row,
                    "code",
                    string.Empty);
                args.Operation.Modify(
                    args.Row,
                    "sourceIdentifier",
                    0);                
            }        

            if (args.Row.HasValueChanged(args.Row.FindField("code"))) {

            }

            //if (args.Row["refID"] is null or DBNull)
            //    return;

            //var refID = Guid.Parse(Convert.ToString(args.Row["refID"]));            

        }

        #endregion
    }
}
