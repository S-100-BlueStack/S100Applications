using JsonFlatten;
using Newtonsoft.Json.Linq;
using S100FC;
using S100FC.S101.FeatureAssociation;
using S100FC.S101.FeatureTypes;
using S100FC.S101.InformationAssociation;
using S100FC.S128.FeatureAssociation;
using S100FC.S128.FeatureTypes;
using System;
using System.Collections.Generic;
using System.Reflection.Metadata;
using System.Text;

namespace TestNisImporter_Multi
{
    public class TestFlattern
    {
        private readonly ITestOutputHelper _output;

        public TestFlattern(ITestOutputHelper output) {
            this._output = output;
            //ArcGIS.Core.Hosting.Host.Initialize();
        }

        [Fact]
        public void Test_RestrictedArea() {
            var restrictedArea = new S100FC.S101.FeatureTypes.RestrictedArea();

            restrictedArea.featureName = [new S100FC.S101.ComplexAttributes.featureName {
                name="Aalborg",
                language = "eng",
                nameUsage = 1,
            }];

            restrictedArea.fixedDateRange = new S100FC.S101.ComplexAttributes.fixedDateRange {
                dateStart = "20270101",
                dateEnd = "20280101"
            };

            var flatten1 = restrictedArea.Flatten("s101.");

            var document = MultiProductFeature.Unflatten(flatten1);

            var value1 = document.As<S100FC.S101.FeatureTypes.RestrictedArea>("S-101");

            value1.status = [1];

            var value2 = document.As("S-101", "RestrictedArea");

            var status = value2.attributeBindingDefinition("status")!.CreateInstance();            

            var flatten2 = document.Flatten();

            System.Diagnostics.Debugger.Break();
        }
    }
}

namespace TestNisImporter_Standard
{
    public class TestFlattern
    {
        private readonly ITestOutputHelper _output;

        public TestFlattern(ITestOutputHelper output) {
            this._output = output;
            //ArcGIS.Core.Hosting.Host.Initialize();
        }

        [Fact]
        public void Test_Dmapper() {
            var instance = new Bridge();

            instance.featureName = [
                    new S100FC.S101.ComplexAttributes.featureName{
                        name = "Hello World 1",
                        language = "eng",
                        nameUsage = 1
                    },
                    new S100FC.S101.ComplexAttributes.featureName{
                        name = "Hello World 2",
                        language = "den",
                        nameUsage = 2
                    },
                ];

            instance.categoryOfOpeningBridge = 3;

            instance.radarConspicuous = false;

            instance.natureOfConstruction = [1, 2];

            instance.colour = [7, 9];
            instance.colourPattern = 2;

            JObject json = JObject.FromObject(instance.attributeBindings);

            IDictionary<string, object> flattened = json.Flatten();

            System.Diagnostics.Debugger.Break();

        }

        [Fact]
        public void Test_FlattenInformationBindings() {
            var informations = new informationBinding[] {
                new informationBinding {
                    association = new QualityOfBathymetricDataComposition(),
                    roleType = "association",
                    role = "theQualityInformation",
                    informationType="SpatialQuality",
                    informationId="{C7C08676-21A0-486C-9054-733727D12C75}",
                },
                new informationBinding {
                    association = new QualityOfBathymetricDataComposition(),
                    roleType = "association",
                    role = "theQualityInformation",
                    informationType="SpatialQuality",
                    informationId="{4ED71F0C-8A01-4566-B9F1-06ADF7186FAC}",
                },
            };

            var flatten = informations.Flatten();

            var instance = AttributeFlattenExtensions.UnflattenInformationBindings(flatten);

            System.Diagnostics.Debugger.Break();
        }

        [Fact]
        public void Test_FlattenFeatureBindings() {
            var features = new featureBinding[] {
                new featureBinding {
                    association = new UpdatedInformation(),
                    roleType = "association",
                    role = "theUpdate",
                    featureType="UpdateInformation",
                    featureId="{C7C08676-21A0-486C-9054-733727D12C75}",
                    Primitive = Primitives.point,
                },
                new featureBinding {
                    association = new UpdatedInformation(),
                    roleType = "association",
                    role = "theUpdate",
                    featureType="UpdateInformation",
                    featureId="{4ED71F0C-8A01-4566-B9F1-06ADF7186FAC}",
                    Primitive = Primitives.surface,
                },
            };

            var flatten = features.Flatten();

            var instance = AttributeFlattenExtensions.UnflattenFeatureBindings(flatten);

            System.Diagnostics.Debugger.Break();
        }

        [Fact]
        public void Test_Json() {
            var jsonFeatureBindings = "[{\"association\":{\"code\":\"ProductMapping\",\"attributes\":[{\"code\":\"categoryOfProductMapping\",\"value\":2}]},\"roleType\":\"association\",\"role\":\"theReference\",\"featureType\":\"ElectronicProduct\",\"featureId\":\"{12eb50d8-7027-47e8-a46f-118729157ad4}\",\"Primitive\":\"surface\"}]";

            var structuredObject = System.Text.Json.JsonSerializer.Deserialize<featureBinding[]>(jsonFeatureBindings);

        }

        [Fact]
        public void Test_FlattenElectronicProduct() {
            var electronicProduct = new ElectronicProduct();
            electronicProduct.classification = "My Classification";

            var flatten1 = electronicProduct.Flatten("s128.");
            var instance1 = AttributeFlattenExtensions.UnflattenFeatureType<ElectronicProduct>(flatten1);



            var productMapping = new ProductMapping();
            productMapping.categoryOfProductMapping = 1;

            var features = new featureBinding[] {
                new featureBinding {
                    association = productMapping,
                    roleType = "association",
                    role = "theReference",
                    featureType="ElectronicProduct",
                    featureId="{C7C08676-21A0-486C-9054-733727D12C75}",
                    Primitive = Primitives.surface,
                }
            };

            var flatten2 = features.Flatten();
            var instance2 = AttributeFlattenExtensions.UnflattenFeatureBindings(flatten2);

            System.Diagnostics.Debugger.Break();
        }

        [Fact]
        public void Test_MandatoryEnumerations() {
            var cardinalBeacon = new CardinalBeacon();

            var flatten = cardinalBeacon.Flatten("s101.");

            var instance1 = AttributeFlattenExtensions.UnflattenFeatureType<CardinalBeacon>(flatten);

            var instance2 = AttributeFlattenExtensions.UnflattenFeatureType(flatten, typeof(CardinalBeacon));

            var structuredObject = JsonUnflattener.Unflatten(flatten)!;

            var properties = JsonUnflattener.GetAllProperties(structuredObject).ToArray();

            System.Diagnostics.Debugger.Break();
        }

        [Fact]
        public void Test_FeatureBinding() {
            var unflatten = AttributeFlattenExtensions.UnflattenFeatureBindings(flattenBridgeAggregation);


            var productMapping = new ProductMapping();
            productMapping.categoryOfProductMapping = 1;

            var featureBinding = new featureBinding {
                association = productMapping,
                roleType = "association",
                role = "theReference",
                featureType = "ElectronicProduct",
                featureId = "{C7C08676-21A0-486C-9054-733727D12C75}",
                Primitive = Primitives.surface,
            };

            AttributeFlattenExtensions.FlattenFields(featureBinding, out string roleType, out string role, out string? featureType, out string featureId, out string? association, out Primitives primitive, "s101.");

            var v = AttributeFlattenExtensions.UnflattenFeatureBinding(roleType,role,featureType, featureId, association, Primitives.surface);

            //new featureBinding<FeatureAssociation.BridgeAggregation>
            System.Diagnostics.Debugger.Break();
        }

        string flattenBridgeAggregation = """
            {
              "featureBinding[0].association.code": "BridgeAggregation",
              "featureBinding[0].association.attributes": {},
              "featureBinding[0].roleType": "aggregation",
              "featureBinding[0].role": "theCollection",
              "featureBinding[0].featureType": "Bridge",
              "featureBinding[0].featureId": "{00332c75-e746-4fea-8a4f-e28b2ef6d0c0}",
              "featureBinding[0].Primitive": "surface"
            }
            """;

        string flattenProductMapping = """
            {
              "featureBinding[0].association.code": "ProductMapping",
              "featureBinding[0].association.attributes.categoryOfProductMapping": 2,
              "featureBinding[0].roleType": "association",
              "featureBinding[0].role": "theReference",
              "featureBinding[0].featureType": "ElectronicProduct",
              "featureBinding[0].featureId": "{85ab0a67-a5ba-42fc-947f-03e09ec76cb8}",
              "featureBinding[0].Primitive": "surface"
            }
            """;
    }
}
