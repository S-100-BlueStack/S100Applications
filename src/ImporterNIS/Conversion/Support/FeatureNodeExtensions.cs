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

        private static (string roleType, string role, string? informationType, string informationId, string? association, string refID)[] _informationBindings = [];

        internal static void AddInformationBindings(this FeatureType featureNode, string UID, informationBinding[]? informationBindings) {
            if (informationBindings is null || !informationBindings.Any())
                return;

            foreach (var binding in informationBindings) {
                AttributeFlattenExtensions.FlattenFields(binding, out string roleType, out string role, out string? informationType, out string informationId, out string? association);

                _informationBindings = [.. _informationBindings, (roleType, role, informationType, informationId, association, UID)];
            }
        }

        internal static void StoreInformationBindings(this Geodatabase destination) {
            if (!_informationBindings.Any())
                return;

            using var informationbindingTable = destination.OpenDataset<Table>(destination.GetName("informationbinding"));
            using var informationbindingBuffer = informationbindingTable.CreateRowBuffer();

            foreach (var binding in _informationBindings) {
                informationbindingBuffer["ps"] = S100FC.S101.Summary.ProductId;
                informationbindingBuffer["roletype"] = binding.roleType;
                informationbindingBuffer["association"] = "{}";
                if (binding.association is not null)
                    informationbindingBuffer["association"] = binding.association;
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
