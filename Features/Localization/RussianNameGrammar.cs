using System;
using System.Collections.Generic;
using DoeQol.Content;
using Il2Cpp;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoeQol.Features.Localization
{
    internal sealed class RussianNameGrammar
    {
        private readonly Dictionary<string, string> _genders = TextCatalog.Read<Dictionary<string, string>>("grammar.ru.json");
        private WeaponNameData _originalWeapons, _weapons;
        private EquippableNameData _originalRings, _rings;
        private NameData _originalDungeons, _dungeons;

        public void Install()
        {
            if (_weapons && _rings && _dungeons && GameManager.weaponNameGenerator == _weapons &&
                GameManager.equippableNameGenerator == _rings && GameManager.nameGenerator == _dungeons) return;
            Restore();
            if (!GameManager.weaponNameGenerator || !GameManager.equippableNameGenerator || !GameManager.nameGenerator) return;
            _originalWeapons = GameManager.weaponNameGenerator;
            _originalRings = GameManager.equippableNameGenerator;
            _originalDungeons = GameManager.nameGenerator;
            try
            {
                // Clone the stable EN lists without changing their order, styles or name IDs.
                // Only grammar changes; no seed-based Generate call or loot reroll is needed.
                _weapons = Object.Instantiate(Resources.Load<WeaponNameData>("WeaponNameData_en"));
                _rings = Object.Instantiate(Resources.Load<EquippableNameData>("EquippableNameData_en"));
                _dungeons = Object.Instantiate(Resources.Load<NameData>("NameData_en"));
                _weapons.hideFlags = _rings.hideFlags = _dungeons.hideFlags = HideFlags.HideAndDontSave;
                _weapons.name = "DOE-QOL Russian weapon names";
                _rings.name = "DOE-QOL Russian ring names";
                _dungeons.name = "DOE-QOL Russian dungeon names";
                _weapons.settings = _rings.settings = _dungeons.settings = NameDataBase.Settings.Gendered_NeuterPlural;
                foreach (var styles in new[] { _weapons.swordBase, _weapons.bowBase, _weapons.axeBase,
                    _weapons.daggerBase, _weapons.hammerBase, _weapons.crossbowBase, _weapons.shieldBase,
                    _weapons.staffBase, _weapons.longSwordBase, _weapons.longAxeBase, _weapons.spearBase,
                    _weapons.flailBase })
                    foreach (var style in styles) Apply(style.words);
                foreach (var list in new[] { _rings.attackRingBase, _rings.defenseRingBase,
                    _rings.elementalRingBase, _rings.auraRingBase, _rings.luckyRingBase }) Apply(list.words);
                foreach (var list in _dungeons.realmBase) Apply(list.words);
                foreach (var list in _dungeons.realmAdds)
                    foreach (var word in list.words) SetForms(word);
                foreach (var list in _dungeons.modeAdds)
                    foreach (var word in list.words) SetForms(word);
                foreach (var word in _weapons.classAdds.words)
                {
                    SetForms(word);
                    word.position = NameDataBase.WordPosition.BeforeBase;
                }
                // Ring classAdds reads the active weapon generator directly, including in native code.
                GameManager.weaponNameGenerator = _weapons;
                GameManager.equippableNameGenerator = _rings;
                GameManager.nameGenerator = _dungeons;
            }
            catch { Restore(); throw; }
        }

        private static void SetForms(NameDataBase.Word word)
        {
            if (string.IsNullOrEmpty(word.word)) return;
            string prefix = word.word.Substring(0, word.word.LastIndexOf('.') + 1);
            word.word = prefix + "var1";
            word.wordM = prefix + "var2";
            word.wordF = prefix + "var3";
            word.wordPl = prefix + "var4";
        }

        private void Apply(Il2CppSystem.Collections.Generic.List<NameDataBase.Word> words)
        {
            foreach (var word in words)
            {
                if (string.IsNullOrEmpty(word.word)) continue; // Reserved native index, retain it.
                if (!_genders.TryGetValue(word.word, out string gender))
                    throw new InvalidOperationException("Missing Russian grammar: " + word.word);
                word.gender = gender switch
                {
                    "male" => NameDataBase.WordGender.Male,
                    "female" => NameDataBase.WordGender.Female,
                    "neuter" or "plural" => NameDataBase.WordGender.Neuter,
                    _ => throw new InvalidOperationException("Unknown Russian gender: " + gender)
                };
                word.plurality = gender == "plural" ? NameDataBase.WordPlurality.Plural : NameDataBase.WordPlurality.Singular;
            }
        }

        public void Restore()
        {
            if (_weapons && GameManager.weaponNameGenerator == _weapons) GameManager.weaponNameGenerator = _originalWeapons;
            if (_rings && GameManager.equippableNameGenerator == _rings) GameManager.equippableNameGenerator = _originalRings;
            if (_dungeons && GameManager.nameGenerator == _dungeons) GameManager.nameGenerator = _originalDungeons;
            if (_weapons) Object.Destroy(_weapons);
            if (_rings) Object.Destroy(_rings);
            if (_dungeons) Object.Destroy(_dungeons);
            _weapons = _originalWeapons = null;
            _rings = _originalRings = null;
            _dungeons = _originalDungeons = null;
        }
    }
}
