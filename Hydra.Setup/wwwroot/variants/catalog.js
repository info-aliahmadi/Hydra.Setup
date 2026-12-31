export const displays = ['Dropdown', 'Buttons', 'Color swatches', 'Image swatches'];
export const flags = {IsEnabled: 'Enabled', IsVariant: 'Variant', Filterable: 'Filter'};

export function attribute(name = '', values = [], display = 2, variant = true) {
    return {
        Key: name.toLowerCase().replaceAll(' ', '_'), DisplayName: name,
        DisplayType: display, IsEnabled: true, IsVariant: variant, Filterable: true,
        Values: values, Colors: {}
    };
}

const color = {
    ...attribute('Color', ['Black', 'White', 'Blue', 'Rose'], 3),
    Colors: {Black: '#232635', White: '#ffffff', Blue: '#3764db', Rose: '#d44769'}
};
const material = attribute('Material', ['Cotton', 'Linen'], 1, false);
const gender = attribute('Gender', ['Women', 'Men', 'Unisex'], 1, false);
const brand = attribute('Brand', [], 1, false);

export const templates = {
    Clothing: [color, attribute('Size', ['XS', 'S', 'M', 'L', 'XL']), material, gender,
        attribute('Occasion', ['Casual', 'Formal'], 1, false)],
    Shoes: [color, attribute('Shoe size', ['37', '38', '39', '40', '41', '42']),
        attribute('Material', ['Leather', 'Canvas'], 1, false), gender],
    Electronics: [color, attribute('Storage', ['128 GB', '256 GB', '512 GB']),
        attribute('RAM', ['8 GB', '16 GB'], 1), brand, attribute('Model', [], 1, false)],
    Jewelry: [attribute('Metal', ['Gold', 'Silver']), attribute('Ring size', ['6', '7', '8', '9'], 1),
        attribute('Weight', [], 1, false), attribute('Stone', ['Ruby', 'Emerald'], 1, false)],
    General: [attribute('Size', ['Small', 'Medium', 'Large'], 1), brand],
    Custom: []
};

export function normalize(types) {
    return types.map((type, DisplayOrder) => ({...type, DisplayOrder}));
}
