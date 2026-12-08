using System;
using System.Collections.Generic;

namespace Sanne.EventBus
{

    internal static class ListenerOrderCache
    {
        private static readonly Dictionary<Type, int> _orders = new Dictionary<Type, int>(32);

        public static int OrderOf(object listener)
        {
            var type = listener.GetType();
            if (_orders.TryGetValue(type, out int order)) return order;

            order = 0;
            var attrs = type.GetCustomAttributes(typeof(ListenerOrderAttribute), inherit: true);
            if (attrs.Length > 0) order = ((ListenerOrderAttribute)attrs[0]).Order;

            _orders[type] = order;
            return order;
        }
    }
}
