using ArcGIS.Core.Data;
using S100FC;

namespace S100Framework.Applications
{

    internal static class FeatureNodeExtensions
    {

        private static informationBinding[]? _informationBindingList = null;

        internal static void SetInformationBindings(this FeatureType featureNode, informationBinding[]? informationBinding) {
            _informationBindingList = informationBinding;
        }
        internal static informationBinding[]? GetInformationBindings(this FeatureType featureNode) {
            if (_informationBindingList is null || !_informationBindingList.Any())
                return [];

            return _informationBindingList;
        }

        private static (string roleType, string role, string? informationType, string informationId, string? association, string refID, string? code)[] _informationBindings = [];

        internal static void AddInformationBindings(this FeatureType featureNode, string UID, informationBinding[]? informationBindings) {
            if (informationBindings is null || !informationBindings.Any())
                return;

            foreach (var binding in informationBindings) {
                AttributeFlattenExtensions.FlattenFields(binding, out string roleType, out string role, out string? informationType, out string informationId, out string? association, "s101.");

                _informationBindings = [.. _informationBindings, (roleType, role, informationType, informationId, association, UID, binding.association?.S100FC_code)];
            }
        }

        internal static void StoreInformationBindings(this Geodatabase destination) {
            if (_informationBindings.Length == 0)
                return;

            using var informationbindingTable = destination.OpenDataset<Table>(destination.GetName("informationbinding"));
            using var informationbindingBuffer = informationbindingTable.CreateRowBuffer();

            foreach (var binding in _informationBindings) {
                informationbindingBuffer["ps"] = S100FC.S101.Summary.ProductId;
                informationbindingBuffer["code"] = binding.code;
                informationbindingBuffer["roletype"] = binding.roleType;
                informationbindingBuffer["attributebindings"] = "{}";
                if (binding.association is not null)
                    informationbindingBuffer["attributebindings"] = binding.association;
                informationbindingBuffer["role"] = binding.role;
                informationbindingBuffer["informationtype"] = binding.informationType;
                informationbindingBuffer["informationid"] = binding.informationId;
                informationbindingBuffer["refID"] = binding.refID;
                //informationbindingsBuffer["sourceidentifier"]

                informationbindingTable.CreateRow(informationbindingBuffer);
            }

        }
    }
}