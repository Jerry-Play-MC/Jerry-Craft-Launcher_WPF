package com.mojang.authlib.properties;

import java.util.ArrayList;
import java.util.Collection;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Test double with the same erased public method signatures the hooks use
 * on Guava's multimap-backed real PropertyMap: get(Object), put(Object,Object)
 * and removeAll(Object).
 */
public class PropertyMap {
    private final Map<String, List<Property>> values = new LinkedHashMap<String, List<Property>>();

    public Collection<Property> get(Object key) {
        List<Property> list = values.get(key);
        return list == null ? Collections.<Property>emptyList() : list;
    }

    public boolean put(Object key, Object value) {
        if (!(key instanceof String) || !(value instanceof Property)) {
            throw new IllegalArgumentException("PropertyMap expects String -> Property");
        }
        List<Property> list = values.get(key);
        if (list == null) {
            list = new ArrayList<Property>();
            values.put((String) key, list);
        }
        list.add((Property) value);
        return true;
    }

    public Collection<Property> removeAll(Object key) {
        List<Property> removed = values.remove(key);
        return removed == null ? Collections.<Property>emptyList() : removed;
    }
}
