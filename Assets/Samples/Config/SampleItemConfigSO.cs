using System;
using System.Collections.Generic;
using UnityEngine;

namespace NFramework.Config.Sample
{
    public enum SampleItemRarity
    {
        Common,
        Rare,
        Epic,
        Legendary
    }

    [Serializable]
    public class SampleItemData
    {
        [SerializeField] private int _id;
        [SerializeField] private string _name;
        [SerializeField] private SampleItemRarity _rarity;
        [SerializeField] private float _price;
        [SerializeField] private bool _isAvailable;
        [SerializeField] private List<string> _tags = new();
        [SerializeField] private string _description;

        public int Id => _id;
        public string Name => _name;
        public SampleItemRarity Rarity => _rarity;
        public float Price => _price;
        public bool IsAvailable => _isAvailable;
        public IReadOnlyList<string> Tags => _tags;
        public string Description => _description;
    }

    [CreateAssetMenu(fileName = "SampleItemConfigSO", menuName = "NFramework/Samples/Config/SampleItemConfigSO")]
    public class SampleItemConfigSO : TsvConfigSO<SampleItemData>
    {
    }
}
