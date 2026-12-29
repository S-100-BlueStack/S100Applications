using Newtonsoft.Json.Linq;
using S100FC;
using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace S100Framework.WPF.ViewModel
{
    public interface IAttributeBindingContainer
    {
        bool HasCapacity(attributeBindingDefinition binding);
        bool HasCapacity(IGrouping<string, informationBindingDefinition> binding);
        bool HasCapacity(IGrouping<string, featureBindingDefinition> binding);

        void AddAttribute(AttributeViewModel attribute);
    }

    public class InformationTypeID(string informationType, string UID)
    {
        public string UID { get; set; } = UID;
        public string InformationType { get; set; } = informationType;

        //public override string ToString() => $"{this.InformationType}:{this.UID}";
        public override string ToString() => $"{this.UID}";
    }

    public class FeatureTypeID(string featureType, string UID)
    {
        public string UID { get; set; } = UID;
        public string FeatureType { get; set; } = featureType;

        //public override string ToString() => $"{this.FeatureType}:{this.UID}";
        public override string ToString() => $"{this.UID}";
    }

    public delegate void AddError(string propertyName, string errorMessage);

    public class attributeBindingDefinitionViewModel : attributeBindingDefinition
    {
        public Action<AddError, attributeBinding>[] Validators { get; set; } = [];
    }

    public abstract class AttributeViewModel : INotifyPropertyChanged
    {
        #region INotifyPropertyChanged

        public event PropertyChangedEventHandler? PropertyChanged = default;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private readonly Dictionary<AttributeViewModel, string> nestedProperties = [];

        protected void SetProperty<T>(ref T backingFiled, T value, [CallerMemberName] string? propertyName = null) {
            System.Diagnostics.Debug.WriteLine($"SetProperty({propertyName})");
            if (string.IsNullOrWhiteSpace(propertyName)) return;

            //if (EqualityComparer<T>.Default.Equals(backingFiled, value)) return;
            //if (backingFiled is AttributeViewModel viewModel) {   // if old value is ViewModel, than we assume that it was subscribed, so - unsubscribe it
            //    viewModel.PropertyChanged -= ChildViewModelChanged;
            //    nestedProperties.Remove(viewModel);
            //}
            //if (value is AttributeViewModel valueViewModel) {
            //    // if new value is ViewModel, than we must subscribe it on PropertyChanged and add it into subscribe dictionary
            //    valueViewModel.PropertyChanged += ChildViewModelChanged;
            //    nestedProperties.Add(valueViewModel, propertyName);
            //}
            backingFiled = value;

            //var _ = propertyName switch {
            //    "ErrorMessage" => "ErrorMessage",
            //    "IsErrorMessageEnabled" => "IsErrorMessageEnabled",
            //    _ => this.code,
            //};

            this.OnPropertyChanged(propertyName);
        }

        private void ChildViewModelChanged(object? sender, PropertyChangedEventArgs e) {
            if (string.IsNullOrEmpty(e.PropertyName)) return;

            // this is child property name, need to get parent property name from dictionary
            string propertyName = e.PropertyName;
            if (sender is AttributeViewModel viewModel) {
                propertyName = this.nestedProperties[viewModel];
            }
            // Rise parent PropertyChanged with parent property name
            this.OnPropertyChanged(propertyName);
        }

        #endregion

        #region Properties        

        public string code { get; init; } = "UNKNOWN";

        #endregion

        public AttributeViewModel(S100FC.attributeBinding attribute) {
            this.attribute = attribute;
            this.code = this.attribute.S100FC_code;
        }

        public S100FC.attributeBinding attribute { get; protected set; }
    }

    public class SimpleAttributeViewModel : AttributeViewModel, INotifyDataErrorInfo
    {
        public SimpleAttributeViewModel(ref SimpleAttribute attribute, attributeBindingDefinition attributeBindingDefinition) : base(attribute) {
            this._attribute = attribute;
            this._attributeBindingDefinition = attributeBindingDefinition;
            this._validators = default;
            if (attributeBindingDefinition is attributeBindingDefinitionViewModel attributeBindingDefinitionViewModel) {
                this._validators = attributeBindingDefinitionViewModel.Validators;
            }

            var type = attribute.GetType();
            this.value = type.GetProperty("value")!.GetValue(attribute);

            var attributes = type.GetCustomAttributes(true);

            //var textPatternConstraint = attributes.SingleOrDefault(e => e is TextPatternConstraint) as TextPatternConstraint;
            //if (textPatternConstraint is not null) {
            //    this._validators = [.. this._validators, () => {
            //        if(this._value is String text){
            //            if(!textPatternConstraint.Regex.IsMatch(text)){
            //                this._errors = $"TextPatternConstraint: {textPatternConstraint.TextPattern}!";
            //            }
            //        }
            //    }];
            //}           
        }

        public string valueType => this._attribute!.valueType;

        private object? _value;

        public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

        public object? value {
            get {
                return this._value;
            }
            set {
                this.attribute.GetType().GetProperty("value")!.SetValue(this._attribute, value);
                this.SetProperty(ref this._value, value);

                this.Validate();
            }
        }

        public S100FC.SimpleAttribute? _attribute { get; init; } = default;

        public int[]? permitedValues => this._attributeBindingDefinition?.permitedValues;

        private attributeBindingDefinition? _attributeBindingDefinition { get; init; } = default;

        private Action<AddError, attributeBinding>[]? _validators { get; init; } = default;

        public bool HasErrors => this._errors.Any();

        public IEnumerable GetErrors(string? propertyName) {
            if (!nameof(this.value).Equals(propertyName)) return Enumerable.Empty<string>();
            return this._errors;
        }

        private void Validate() {
            this._errors = [];
            if (this._validators is not null && this._validators.Any())
                foreach (var action in this._validators) {
                    if (this._attribute is not null)
                        action.Invoke(this.AddError, this._attribute);
                }
        }

        private void AddError(string propertyName, string error) {
            this._errors = [.. this._errors, error];
        }

        private string[] _errors = [];
    }

    public class DateAttributeViewModel : AttributeViewModel
    {
        public DateAttributeViewModel(ref DateAttribute attribute, attributeBindingDefinition attributeBindingDefinition) : base(attribute) {
            this._attribute = attribute;
            this._attributeBindingDefinition = attributeBindingDefinition;

            this.value = (DateTime?)attribute.GetType().GetProperty("value")!.GetValue(attribute);
        }

        public string valueType => this._attribute!.valueType;

        private DateTime? _value;

        public DateTime? value {
            get {
                return this._value;
            }
            set {
                if (value != null) {
                    var date = DateOnly.FromDateTime(value.Value);
                    this.attribute.GetType().GetProperty("value")!.SetValue(this._attribute, date);
                }
                else
                    this.attribute.GetType().GetProperty("value")!.SetValue(this._attribute, default);
                this.SetProperty(ref this._value, value);
            }
        }

        public S100FC.DateAttribute? _attribute { get; init; } = default;

        private S100FC.attributeBindingDefinition? _attributeBindingDefinition { get; init; } = default;
    }

    public class DateTimeAttributeViewModel : AttributeViewModel
    {
        public DateTimeAttributeViewModel(ref DateTimeAttribute attribute, attributeBindingDefinition attributeBindingDefinition) : base(attribute) {
            this._attribute = attribute;
            this._attributeBindingDefinition = attributeBindingDefinition;

            this.value = (DateTime?)attribute.GetType().GetProperty("value")!.GetValue(attribute);
        }

        public string valueType => this._attribute!.valueType;

        private DateTime? _value;

        public DateTime? value {
            get {
                return this._value;
            }
            set {
                this.attribute.GetType().GetProperty("value")!.SetValue(this._attribute, value);
                this.SetProperty(ref this._value, value);
            }
        }

        public S100FC.DateTimeAttribute? _attribute { get; init; } = default;

        private S100FC.attributeBindingDefinition? _attributeBindingDefinition { get; init; } = default;
    }

    public class ComplexAttributeViewModel : AttributeViewModel, IAttributeBindingContainer, INotifyDataErrorInfo
    {
        public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

        private string _errorMessage = string.Empty;

        public string ErrorMessage {
            get {
                return this._errorMessage;
            }
            set {
                this.SetProperty(ref this._errorMessage, value);

                this.IsErrorMessageEnabled = !string.IsNullOrEmpty(value);
            }
        }

        private bool _isErrorMessageEnabled;

        public bool IsErrorMessageEnabled {
            get {
                return this._isErrorMessageEnabled;
            }
            set {
                this.SetProperty(ref this._isErrorMessageEnabled, value);
            }
        }

        public attributeBindingDefinition[] attributeBindingsCatalogue { get; init; } = [];

        public ObservableCollection<AttributeViewModel> attributeBindings { get; set; } = [];

        public ComplexAttributeViewModel(ref ComplexAttribute attribute, IEnumerable<XElement> rules) : base(attribute) {
            this._attribute = attribute;

            this.attributeBindingsCatalogue = this._attribute.attributeBindingsCatalogue;

            this.attributeBindings.CollectionChanged += (s, e) => {
                if (e.OldItems is not null) {
                    foreach (var item in e.OldItems) {
                        if (item is SimpleAttributeViewModel simpleAttributeViewModel) {
                            this._attribute.RemoveAttribute(simpleAttributeViewModel.attribute);
                        }
                        if (item is ComplexAttributeViewModel complexAttributeViewModel) {
                            this._attribute.RemoveAttribute(complexAttributeViewModel.attribute);
                        }

                        if (item is AttributeViewModel attribute) {
                            attribute.PropertyChanged -= this.Viewmodel_PropertyChanged;
                        }
                    }
                }
                if (e.NewItems is not null) {
                    foreach (var item in e.NewItems) {
                        if (item is SimpleAttributeViewModel simpleAttribute) {
                            simpleAttribute.PropertyChanged += this.Viewmodel_PropertyChanged;
                        }
                        else if (item is ComplexAttributeViewModel complexAttribute) {
                            complexAttribute.PropertyChanged += this.Viewmodel_PropertyChanged;
                        }
                    }
                }
            };

            foreach (var e in attribute.attributeBindings.OrderBy(e => this.attributeBindingsCatalogue.Single(a => a.attribute.Equals(e.S100FC_code)).order)) {
                var attributeBindingDefinition = this.attributeBindingsCatalogue.Single(a => a.attribute.Equals(e.S100FC_code));

                if (e is SimpleAttribute simpleAttribute) {
                    var viewmodel = new SimpleAttributeViewModel(ref simpleAttribute, attributeBindingDefinition);
                    this.attributeBindings.Add(viewmodel);
                }
                else if (e is ComplexAttribute complexAttribute) {
                    //TODO: Missing total rule list!
                    var viewmodel = new ComplexAttributeViewModel(ref complexAttribute, rules);
                    this.attributeBindings.Add(viewmodel);
                }
            }

            Action<AddError, attributeBinding>[] ConditionalMandatory(XElement e) {                
                var _subAttributes = e.Element("subAttributeBinding")!.Elements("attribute").Select(e => e.Attribute("ref")!.Value).ToArray();

                var condition = e.Element("condition");
                if (condition is not null) {
                    var _ = e.Attribute("attribute")!.Value;

                    var _attribute = e.Element("condition")!.Element("attribute")!.Value;
                    var _operator = e.Element("condition")!.Element("operator")!.Value;
                    var _value = e.Element("condition")!.Element("value")!.Value;

                    Action<AddError, attributeBinding> validator = (action, instance) => {
                        if (instance is ComplexAttribute complexAttribute) {
                            var v = complexAttribute.attributeBindings.Single(e => e.S100FC_code.Equals(_attribute));

                            bool match = false;
                            if (v is BooleanAttribute booleanAttribute) {
                                match = _operator switch {
                                    "eq" => booleanAttribute.value.Equals(bool.Parse(_value)),
                                    "ne" => !booleanAttribute.value.Equals(bool.Parse(_value)),
                                    _ => false,
                                };
                            }
                            else if (v is IntegerAttribute integerAttribute) {
                                match = _operator switch {
                                    "eq" => integerAttribute.value.Equals(int.Parse(_value)),
                                    "ne" => !integerAttribute.value.Equals(int.Parse(_value)),
                                    _ => false,
                                };
                            }
                            else if (v is EnumerationAttribute enumerationAttribute) {
                                match = _operator switch {
                                    "eq" => enumerationAttribute.value.Equals(int.Parse(_value)),
                                    "ne" => !enumerationAttribute.value.Equals(int.Parse(_value)),
                                    _ => false,
                                };
                            }
                            else if (v is CodeListAttribute codeListAttribute) {
                                match = _operator switch {
                                    "eq" => codeListAttribute.value.Equals(int.Parse(_value)),
                                    "ne" => !codeListAttribute.value.Equals(int.Parse(_value)),
                                    _ => false,
                                };
                            }

                            if (match) {
                                var containsAttribute = false;
                                var subAttributes = e.Element("subAttributeBinding")!.Elements("attribute").Select(e => e.Attribute("ref")!.Value).ToArray();
                                foreach (var subAttribute in subAttributes) {
                                    if (default != complexAttribute.attributeBindings.SingleOrDefault(e => e.S100FC_code.Equals(subAttribute)))
                                        containsAttribute = true;
                                }

                                if (!containsAttribute) {
                                    var sign = _operator switch {
                                        "eq" => "=",
                                        "ne" => "\u2260",
                                        _ => throw new InvalidOperationException(),
                                    };
                                    var error = $"The sub-attribute {_attribute} {sign} {_value}, the sub-attributes {string.Join(',', subAttributes)} ara mandatory.";
                                    action(_, error);
                                }
                            }
                        }
                    };
                    return [.. this._validators, validator];
                }
                else {
                    Action<AddError, attributeBinding> validator = (action, instance) => {
                        if (instance is ComplexAttribute complexAttribute) {
                            var containsAttribute = false;
                            var subAttributes = e.Element("subAttributeBinding")!.Elements("attribute").Select(e => e.Attribute("ref")!.Value).ToArray();
                            foreach (var subAttribute in subAttributes) {
                                if (default != complexAttribute.attributeBindings.SingleOrDefault(e => e.S100FC_code.Equals(subAttribute)))
                                    containsAttribute = true;
                            }

                            if (!containsAttribute) {
                                var error = $"For each instance of {_attribute.S100FC_code},  at least one of the sub-attributes {string.Join(',', subAttributes)} must be populated.";
                                action(code, error);
                            }
                        }
                    };
                    return [.. this._validators, validator];
                }
            }

            foreach (var e in rules) {
                if (e.Attribute("attribute") is null) {
                    var _ = e.Attribute("code")!.Value;
                    
                    var type = e.Element("type")!.Value;

                    if (this.code.Equals(_)) {
                        if ("ConditionalMandatory".Equals(type)) {
                            this._validators = ConditionalMandatory(e);                            
                        }
                    }
                    else if (default != this.attributeBindingsCatalogue.SingleOrDefault(e => e.attribute.Equals(_))) {
                        ;
                    }
                }
                else {
                    var _ = e.Attribute("attribute")!.Value;

                    var type = e.Element("type")!.Value;

                    if ("ConditionalMandatory".Equals(type)) {
                        this._validators = ConditionalMandatory(e);
                    }
                }
            }

            this.Validate();

            //note: Must be added right by the end!
            this.attributeBindings.CollectionChanged += (s, e) => {
                base.OnPropertyChanged(nameof(this.attributeBindings));
                this.Validate();
            };            
        }

        public bool HasCapacity(attributeBindingDefinition binding) {
            var count = this.attributeBindings.Count(e => e.code.Equals(binding.attribute));
            return binding.upper > count;
        }

        public bool HasCapacity(IGrouping<string, informationBindingDefinition> binding) {
            return false;
        }

        public bool HasCapacity(IGrouping<string, featureBindingDefinition> binding) {
            return false;
        }

        public void AddAttribute(AttributeViewModel attributeBinding) {
            this.attributeBindings.Add(attributeBinding);
            this._attribute?.SetAttribute(attributeBinding.attribute);
        }

        private void Viewmodel_PropertyChanged(object? sender, PropertyChangedEventArgs e) {
            //base.OnPropertyChanged(e.PropertyName);
            //base.OnPropertyChanged(this.code);
            this.Validate();
            base.OnPropertyChanged(nameof(this.attributeBindings));
        }

        private Action<AddError, attributeBinding>[] _validators { get; init; } = [];

        public bool HasErrors => this._errors.Any();

        public IEnumerable GetErrors(string? propertyName) {
            if (!nameof(this.attributeBindings).Equals(propertyName)) return Enumerable.Empty<string>();
            return this._errors;
        }

        private void Validate() {
            var hasErrors = this.HasErrors;

            this._errors = [];
            if (this._validators is not null && this._validators.Any())
                foreach (var action in this._validators) {
                    action.Invoke(this.AddError, this._attribute);
                }

            if (this.HasErrors) {
                this.ErrorMessage = string.Join(Environment.NewLine, this._errors);

                this.OnPropertyChanged(nameof(this.attributeBindings));
            }

            if (this.IsErrorMessageEnabled != this.HasErrors) {
                this.OnPropertyChanged(nameof(this.attributeBindings));
                this.IsErrorMessageEnabled = this.HasErrors;
            }
        }

        public void AddError(string propertyName, string error) {
            this._errors = [.. this._errors, error];
        }

        private string[] _errors = [];

        private readonly S100FC.ComplexAttribute? _attribute = default;
    }

    public class InformationBindingViewModel : INotifyPropertyChanged
    {
        #region INotifyPropertyChanged
        public event PropertyChangedEventHandler? PropertyChanged = default;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        protected bool SetProperty<T>(ref T backingField, T newValue, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null) {
            if (EqualityComparer<T>.Default.Equals(backingField, newValue))
                return false;

            backingField = newValue;
            this.OnPropertyChanged(propertyName);

            this.ValidateProperty(propertyName!, newValue);
            return true;
        }
        #endregion

        #region INotifyDataErrorInfo
        public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged = default;

        public bool HasErrors => this._errors.Any();

        public IEnumerable GetErrors(string propertyName) => "associations".Equals(propertyName) ? this._errors.Values.SelectMany(x => x) ?? Enumerable.Empty<string>() : Enumerable.Empty<string>();

        private void ValidateProperty(string propertyName, object? value) {
            if (propertyName == nameof(this.roleType)) {
                var s = (string?)value ?? string.Empty;
                this.SetError(propertyName, string.IsNullOrWhiteSpace(s) ? "roleType is required." : null);
            }
            if (propertyName == nameof(this.role)) {
                var s = (string?)value ?? string.Empty;
                this.SetError(propertyName, string.IsNullOrWhiteSpace(s) ? "role is required." : null);
            }
            if (propertyName == nameof(this.informationType)) {
                var s = (string?)value ?? string.Empty;
                this.SetError(propertyName, string.IsNullOrWhiteSpace(s) ? "informationType is required." : null);
            }
            if (propertyName == nameof(this.informationUID)) {
                this.SetError(propertyName, value is null ? "informationUID is required." : null);
            }

            // Notify that HasErrors might have changed
            this.OnPropertyChanged(nameof(this.HasErrors));
        }

        private void SetError(string propertyName, string? error) {
            var had = this._errors.Remove(propertyName);
            if (!string.IsNullOrEmpty(error))
                this._errors[propertyName] = [error];

            if (had || !string.IsNullOrEmpty(error))
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
        }

        private readonly Dictionary<string, List<string>> _errors = [];
        #endregion

        public string association { get; init; }

        public InformationBindingViewModel(IGrouping<string, informationBindingDefinition> informationBinding) {
            this._informationBindingDefinitions = [.. informationBinding];

            this.association = informationBinding.Key;

            foreach (var e in this._informationBindingDefinitions) {
                this.roles.Add(e.role);
            }

            this.PropertyChanged += (s, e) => {
                if (string.IsNullOrEmpty(e.PropertyName)) {
                    this._informationBindingDefinition = null;
                    this.role = null;
                    this.roleType = null;
                    this.informationTypes.Clear();
                    this.informationType = null;
                    this.informationUIDs.Clear();
                    this.informationUID = null;
                }
                else if (e.PropertyName.Equals(nameof(this.role))) {
                    this._informationBindingDefinition = this._informationBindingDefinitions.Single(e => e.role.Equals(this.role));
                    this.roleType = this._informationBindingDefinition.roleType;

                    this.informationType = null;
                    this.informationTypes.Clear();
                    foreach (var featureType in this._informationBindingDefinition.informationTypes) {
                        this.informationTypes.Add(featureType);
                    }

                    this.informationUID = null;
                    this.informationUIDs.Clear();
                }
                else if (e.PropertyName.Equals(nameof(this.informationType))) {
                }
                else if (e.PropertyName.Equals(nameof(this.informationUID))) {
                    if (this.informationUID is not null) {
                        if (!this.informationUIDs.Contains(this.informationUID)) {
                            this.informationUIDs.Insert(0, this.informationUID);
                        }
                    }
                }
                //this.Validate();
            };

            this.role = this.roles[0];

            this.ValidateProperty(nameof(this.roleType), this.roleType);
            this.ValidateProperty(nameof(this.role), this.role);
            this.ValidateProperty(nameof(this.informationType), this.informationType);
            this.ValidateProperty(nameof(this.informationUID), this.informationUID);
        }

        private informationBindingDefinition? _informationBindingDefinition { get; set; } = null;

        public informationBindingDefinition? informationBindingDefinition => this._informationBindingDefinition;

        private string? _roleType;
        public string? roleType {
            get => this._roleType;
            set {
                this.SetProperty(ref this._roleType, value);
            }
        }

        public ObservableCollection<string> roles { get; init; } = [];

        public ObservableCollection<string> informationTypes { get; init; } = [];

        public ObservableCollection<InformationTypeID> informationUIDs { get; init; } = [];

        private string? _role;
        public string? role {
            get => this._role;
            set {
                this.SetProperty(ref this._role, value);
                this.informationType = null;
            }
        }

        private string? _informationType;

        public string? informationType {
            get => this._informationType;
            set {
                this.SetProperty(ref this._informationType, value);
                this.informationUID = null;
            }
        }

        private InformationTypeID? _informationUID;

        public InformationTypeID? informationUID {
            get => this._informationUID;
            set {
                this.SetProperty(ref this._informationUID, value);
            }
        }

        private readonly informationBindingDefinition[] _informationBindingDefinitions;
    }

    public class FeatureBindingViewModel : INotifyPropertyChanged, INotifyDataErrorInfo
    {
        #region INotifyPropertyChanged
        public event PropertyChangedEventHandler? PropertyChanged = default;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        protected bool SetProperty<T>(ref T backingField, T newValue, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null) {
            if (EqualityComparer<T>.Default.Equals(backingField, newValue))
                return false;

            backingField = newValue;
            this.OnPropertyChanged(propertyName);

            this.ValidateProperty(propertyName!, newValue);
            return true;
        }
        #endregion

        #region INotifyDataErrorInfo
        public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged = default;

        public bool HasErrors => this._errors.Any();

        public IEnumerable GetErrors(string propertyName) => "associations".Equals(propertyName) ? this._errors.Values.SelectMany(x => x) ?? Enumerable.Empty<string>() : Enumerable.Empty<string>();

        private void ValidateProperty(string propertyName, object? value) {
            if (propertyName == nameof(this.roleType)) {
                var s = (string?)value ?? string.Empty;
                this.SetError(propertyName, string.IsNullOrWhiteSpace(s) ? "roleType is required." : null);
            }
            if (propertyName == nameof(this.role)) {
                var s = (string?)value ?? string.Empty;
                this.SetError(propertyName, string.IsNullOrWhiteSpace(s) ? "role is required." : null);
            }
            if (propertyName == nameof(this.featureType)) {
                var s = (string?)value ?? string.Empty;
                this.SetError(propertyName, string.IsNullOrWhiteSpace(s) ? "featureType is required." : null);
            }
            if (propertyName == nameof(this.featureUID)) {
                this.SetError(propertyName, value is null ? "featureUID is required." : null);
            }

            // Notify that HasErrors might have changed
            this.OnPropertyChanged(nameof(this.HasErrors));
        }

        private void SetError(string propertyName, string? error) {
            var had = this._errors.Remove(propertyName);
            if (!string.IsNullOrEmpty(error))
                this._errors[propertyName] = [error];

            if (had || !string.IsNullOrEmpty(error))
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
        }

        private readonly Dictionary<string, List<string>> _errors = [];
        #endregion

        public string association { get; init; }

        public FeatureBindingViewModel(IGrouping<string, featureBindingDefinition> featureBindings, Guid uuid) {
            this._featureBindingDefinitions = [.. featureBindings];

            this._uuid = uuid;

            this.association = featureBindings.Key;

            foreach (var e in this._featureBindingDefinitions) {
                this.roles.Add(e.role);
            }

            this.PropertyChanged += (s, e) => {
                if (string.IsNullOrEmpty(e.PropertyName)) {
                    this._featureBindingDefinition = null;

                    this.role = null;
                    this.roleType = null;
                    this.featureTypes.Clear();
                    this.featureType = null;
                    this.featureUIDs.Clear();
                    this.featureUID = null;
                }
                else if (e.PropertyName.Equals(nameof(this.role))) {
                    this._featureBindingDefinition = this._featureBindingDefinitions.Single(e => e.role.Equals(this.role));
                    this.roleType = this._featureBindingDefinition.roleType;

                    this.featureType = null;
                    this.featureTypes.Clear();
                    foreach (var featureType in this._featureBindingDefinition.featureTypes) {
                        this.featureTypes.Add(featureType);
                    }

                    this.featureUID = null;
                    this.featureUIDs.Clear();
                }
                else if (e.PropertyName.Equals(nameof(this.featureType))) {
                }
                else if (e.PropertyName.Equals(nameof(this.featureUID))) {
                    if (this.featureUID is not null) {
                        if (!this.featureUIDs.Contains(this.featureUID)) {
                            this.featureUIDs.Insert(0, this.featureUID);
                        }
                    }
                }
                //this.Validate();
            };

            this.ValidateProperty(nameof(this.roleType), this.roleType);
            this.ValidateProperty(nameof(this.role), this.role);
            this.ValidateProperty(nameof(this.featureType), this.featureType);
            this.ValidateProperty(nameof(this.featureUID), this.featureUID);
            this.ValidateProperty(nameof(this.primitive), this.primitive);
        }

        private featureBindingDefinition? _featureBindingDefinition { get; set; } = null;

        public featureBindingDefinition? featureBindingDefinition => this._featureBindingDefinition;

        private string? _roleType;
        public string? roleType {
            get => this._roleType;
            set {
                this.SetProperty(ref this._roleType, value);
            }
        }

        public ObservableCollection<string> roles { get; init; } = [];

        public ObservableCollection<string> featureTypes { get; init; } = [];

        public ObservableCollection<FeatureTypeID> featureUIDs { get; init; } = [];

        private readonly Guid _uuid;

        public Guid Uuid => _uuid;

        private string? _role;
        public string? role {
            get => this._role;
            set {
                this.SetProperty(ref this._role, value);
                this.featureType = null;
            }
        }

        private string? _featureType;

        public string? featureType {
            get => this._featureType;
            set {
                this.SetProperty(ref this._featureType, value);
                this.featureUID = null;
            }
        }

        private FeatureTypeID? _featureUID;

        public FeatureTypeID? featureUID {
            get => this._featureUID;
            set {
                this.SetProperty(ref this._featureUID, value);
            }
        }

        private Primitives? _primitive;

        public Primitives? primitive {
            get => this._primitive;
            set {
                this.SetProperty(ref this._primitive, value);
            }
        }

        private readonly featureBindingDefinition[] _featureBindingDefinitions;

        //public static explicit operator featureBinding(FeatureBindingViewModel viewmodel) {
        //    return null;
        //}
    }
}
