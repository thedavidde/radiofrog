#!/usr/bin/python3
"""Radiofrog für Linux – Start der GTK-Oberfläche."""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gi
gi.require_version('Gtk', '3.0')
gi.require_version('Gdk', '3.0')
gi.require_version('Atk', '1.0')
from app import main

if __name__ == '__main__':
    main()
