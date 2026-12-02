using System.Reflection;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// The catalogue is the list of public settings. Each one appears once.
    /// </summary>
    public sealed class SettingCatalogueTests
    {
        /// <summary>
        /// Every public setting on the option types is in the catalogue, and the catalogue has no extra name.
        /// </summary>
        [Fact]
        public void Catalogue_ListsEachPublicSettingOnce
            (
            )
        {
            HashSet<String> Catalogue = new HashSet<String>(StringComparer.Ordinal);
            foreach (SettingCatalogueEntry Entry in SettingCatalogue.Entries)
            {
                Assert.False(String.IsNullOrWhiteSpace(Entry.Name));
                Assert.False(String.IsNullOrWhiteSpace(Entry.Description));
                Assert.True(
                    Catalogue.Add(Entry.Name),
                    "Duplicate catalogue name " + Entry.Name);
            }

            HashSet<String> Properties = new HashSet<String>(StringComparer.Ordinal);
            AddProperties(Properties, typeof(HaulBuilderOptions), "");
            Assert.Equal(
                Properties.OrderBy(Name => Name),
                Catalogue.OrderBy(Name => Name));
        }

        /// <summary>
        /// Adds readable public properties. The three option groups are expanded instead of listed.
        /// </summary>
        /// <param name="Names">Names collected so far.</param>
        /// <param name="Type">Type whose properties are added.</param>
        /// <param name="Prefix">Path in front of each name. Empty on the root options.</param>
        private static void AddProperties
            (
            HashSet<String> Names,
            Type Type,
            String Prefix
            )
        {
            PropertyInfo[] Properties = Type.GetProperties(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            foreach (PropertyInfo Property in Properties)
            {
                if (!Property.CanRead || (Property.GetIndexParameters().Length > 0))
                {
                    continue;
                }

                // The group objects are not settings. Their fields are.
                if (Property.PropertyType == typeof(HaulOptimizationOptions))
                {
                    AddProperties(Names, Property.PropertyType, "Optimization.");
                    continue;
                }

                if (Property.PropertyType == typeof(DieselOptions))
                {
                    AddProperties(Names, Property.PropertyType, "Diesel.");
                    continue;
                }

                if (Property.PropertyType == typeof(PondingOptions))
                {
                    AddProperties(Names, Property.PropertyType, "Ponding.");
                    continue;
                }

                Names.Add(Prefix + Property.Name);
            }
        }
    }
}
